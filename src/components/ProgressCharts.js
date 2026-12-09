import { useMemo, useState } from 'react';
import { Pressable, StyleSheet, Text, View } from 'react-native';
import { barHeights, linePositions } from '../lib/progressVisualization';
import { calmColors as colors, calmRadius as radius } from '../theme';
import { calmSheet } from './calm';

function ChartShell({ title, subtitle, children }) {
  return (
    <View style={styles.card}>
      <Text style={styles.cardTitle}>{title}</Text>
      {subtitle ? <Text style={styles.muted}>{subtitle}</Text> : null}
      {children}
    </View>
  );
}

function EmptyOrSingle({ state, formatValue }) {
  if (!state || state.kind === 'series') return null;
  if (state.kind === 'empty') {
    return <Text style={styles.muted}>{state.message}</Text>;
  }
  const point = state.points[0];
  return (
    <View style={styles.singleBox}>
      <Text style={styles.budgetLine}>
        {point.date}: {formatValue ? formatValue(point.value) : `${point.value} ${point.unit || ''}`.trim()}
      </Text>
      <Text style={styles.muted}>{state.message}</Text>
    </View>
  );
}

function SelectedValue({ selected, formatValue }) {
  if (!selected) return null;
  return (
    <Text style={styles.selected} numberOfLines={2}>
      {selected.date}
      {': '}
      {formatValue ? formatValue(selected.value) : `${selected.value}${selected.unit ? ` ${selected.unit}` : ''}`}
      {selected.detail ? ` · ${selected.detail}` : ''}
      {selected.target != null ? ` · target ${selected.target}${selected.unit ? ` ${selected.unit}` : ''}` : ''}
    </Text>
  );
}

function TickLabels({ points }) {
  if (!Array.isArray(points) || points.length === 0) return null;
  return (
    <View style={styles.tickRow}>
      {points.map((item) => (
        <View key={`tick-${item.key}`} style={styles.tickSlot}>
          <Text style={styles.tick} numberOfLines={1}>
            {item.showLabel ? item.label : ' '}
          </Text>
        </View>
      ))}
    </View>
  );
}

export function BarHistoryChart({
  title,
  subtitle,
  state,
  accent = colors.focus,
  formatValue,
}) {
  const [selectedKey, setSelectedKey] = useState(null);
  const bars = useMemo(
    () => (state?.kind === 'series' ? barHeights(state.points) : []),
    [state],
  );
  const selected = bars.find((item) => item.key === selectedKey) || null;

  return (
    <ChartShell title={title} subtitle={subtitle}>
      <EmptyOrSingle state={state} formatValue={formatValue} />
      {bars.length ? (
        <>
          <View style={styles.barChart}>
            {bars.map((item) => {
              const active = item.key === selectedKey;
              return (
                <Pressable
                  key={item.key}
                  accessibilityRole="button"
                  accessibilityLabel={`${item.date} ${item.value} ${item.unit || ''}`}
                  onPress={() => setSelectedKey(active ? null : item.key)}
                  style={styles.barCol}
                >
                  <View style={styles.barTrack}>
                    <View
                      style={[
                        styles.barFill,
                        {
                          height: `${item.heightPercent}%`,
                          backgroundColor: accent,
                          opacity: active ? 1 : 0.85,
                        },
                      ]}
                    />
                  </View>
                </Pressable>
              );
            })}
          </View>
          <TickLabels points={bars} />
          <SelectedValue selected={selected} formatValue={formatValue} />
          <Text style={styles.hint}>Tap a bar to inspect the recorded value.</Text>
        </>
      ) : null}
    </ChartShell>
  );
}

export function WeightTrendChart({ state, formatValue }) {
  const [selectedKey, setSelectedKey] = useState(null);
  const dots = useMemo(
    () => (state?.kind === 'series' ? linePositions(state.points) : []),
    [state],
  );
  const selected = dots.find((item) => item.key === selectedKey) || null;

  return (
    <ChartShell title="Weight history" subtitle="Recorded progress weights only (kg)">
      <EmptyOrSingle state={state} formatValue={formatValue} />
      {dots.length ? (
        <>
          <View style={styles.lineArea}>
            <View style={styles.lineGuide} />
            {dots.map((item) => {
              const active = item.key === selectedKey;
              return (
                <Pressable
                  key={item.key}
                  accessibilityRole="button"
                  accessibilityLabel={`${item.date} ${item.value} kg`}
                  onPress={() => setSelectedKey(active ? null : item.key)}
                  style={[
                    styles.dotHit,
                    {
                      left: `${item.xPercent}%`,
                      bottom: `${item.yPercent}%`,
                    },
                  ]}
                >
                  <View style={[styles.dot, active ? styles.dotActive : null]} />
                  <View style={[styles.stem, { height: `${Math.max(8, item.yPercent)}%` }]} />
                </Pressable>
              );
            })}
          </View>
          <TickLabels points={dots} />
          <SelectedValue selected={selected} formatValue={formatValue} />
          <Text style={styles.hint}>Tap a point to inspect the recorded weight.</Text>
        </>
      ) : null}
    </ChartShell>
  );
}

export function AdherenceStackChart({ state }) {
  const [selectedKey, setSelectedKey] = useState(null);
  const days = state?.kind === 'series' || state?.kind === 'single' ? state.points : [];
  const max = Math.max(...days.map((item) => item.total), 1);
  const selected = days.find((item) => item.key === selectedKey) || null;

  return (
    <ChartShell title="Meal adherence" subtitle="Completed · skipped · planned (not selected-as-completed)">
      <EmptyOrSingle
        state={state?.kind === 'empty' ? state : null}
        formatValue={(value) => `${value} slot${value === 1 ? '' : 's'}`}
      />
      {days.length ? (
        <>
          <View style={styles.barChart}>
            {days.map((item) => {
              const active = item.key === selectedKey;
              const completedH = (item.completed / max) * 100;
              const skippedH = (item.skipped / max) * 100;
              const plannedH = (item.planned / max) * 100;
              return (
                <Pressable
                  key={item.key}
                  accessibilityRole="button"
                  accessibilityLabel={`${item.date} ${item.completed} completed ${item.skipped} skipped ${item.planned} planned`}
                  onPress={() => setSelectedKey(active ? null : item.key)}
                  style={styles.barCol}
                >
                  <View style={styles.barTrack}>
                    <View style={{ height: `${plannedH}%`, width: '100%', backgroundColor: colors.peach, opacity: active ? 1 : 0.9 }} />
                    <View style={{ height: `${skippedH}%`, width: '100%', backgroundColor: colors.pink, opacity: active ? 1 : 0.9 }} />
                    <View style={{ height: `${completedH}%`, width: '100%', backgroundColor: colors.green, opacity: active ? 1 : 0.9 }} />
                  </View>
                </Pressable>
              );
            })}
          </View>
          <TickLabels points={days} />
          <View style={styles.legendRow}>
            <Text style={styles.legendItem}>■ Completed</Text>
            <Text style={[styles.legendItem, { color: '#9B2C3F' }]}>■ Skipped</Text>
            <Text style={styles.legendItem}>■ Planned</Text>
          </View>
          {selected ? (
            <Text style={styles.selected}>
              {selected.date}: {selected.completed} completed · {selected.skipped} skipped · {selected.planned} planned
            </Text>
          ) : null}
          <Text style={styles.hint}>Tap a day to inspect adherence counts.</Text>
        </>
      ) : null}
    </ChartShell>
  );
}

export function WaterHistoryChart({ state, formatValue }) {
  const [selectedKey, setSelectedKey] = useState(null);
  const points = state?.kind === 'series' || state?.kind === 'single' ? state.points : [];
  const max = Math.max(
    ...points.map((item) => Math.max(Number(item.value) || 0, Number(item.target) || 0)),
    1,
  );
  const selected = points.find((item) => item.key === selectedKey) || null;

  if (state?.kind === 'empty') {
    return (
      <ChartShell title="Water intake" subtitle="Completed intake vs each day’s target">
        <Text style={styles.muted}>{state.message}</Text>
      </ChartShell>
    );
  }

  return (
    <ChartShell title="Water intake" subtitle="Completed intake vs each day’s target">
      {state?.kind === 'single' ? <Text style={styles.muted}>{state.message}</Text> : null}
      {points.length ? (
        <>
          <View style={styles.barChart}>
            {points.map((item) => {
              const active = item.key === selectedKey;
              const intakeH = ((Number(item.value) || 0) / max) * 100;
              const targetH = item.target != null ? (Number(item.target) / max) * 100 : null;
              return (
                <Pressable
                  key={item.key}
                  accessibilityRole="button"
                  accessibilityLabel={`${item.date} ${item.value} ml${item.target != null ? ` target ${item.target}` : ''}`}
                  onPress={() => setSelectedKey(active ? null : item.key)}
                  style={styles.barCol}
                >
                  <View style={styles.barTrack}>
                    {targetH != null ? (
                      <View
                        pointerEvents="none"
                        style={[styles.targetMark, { bottom: `${targetH}%` }]}
                      />
                    ) : null}
                    <View
                      style={[
                        styles.barFill,
                        {
                          height: `${Math.max(6, intakeH)}%`,
                          backgroundColor: colors.blue,
                          opacity: active ? 1 : 0.9,
                        },
                      ]}
                    />
                  </View>
                </Pressable>
              );
            })}
          </View>
          <TickLabels points={points} />
          <SelectedValue selected={selected} formatValue={formatValue} />
          <Text style={styles.hint}>Blue bars = completed intake. Tick mark = that day’s target.</Text>
        </>
      ) : null}
    </ChartShell>
  );
}

const styles = calmSheet({
  card: {
    backgroundColor: colors.white,
    borderRadius: radius.card,
    borderWidth: 1,
    borderColor: colors.border,
    padding: 14,
    gap: 8,
    overflow: 'hidden',
  },
  cardTitle: {
    fontSize: 17,
    fontWeight: '800',
    color: colors.text,
  },
  muted: {
    fontSize: 14,
    lineHeight: 20,
    color: colors.muted,
  },
  budgetLine: {
    fontSize: 15,
    fontWeight: '700',
    color: colors.text,
  },
  singleBox: {
    gap: 4,
    backgroundColor: colors.lavender,
    borderRadius: radius.input,
    padding: 10,
  },
  barChart: {
    flexDirection: 'row',
    alignItems: 'flex-end',
    gap: 2,
    minHeight: 140,
    paddingTop: 8,
    paddingHorizontal: 4,
  },
  barCol: {
    flex: 1,
    minWidth: 0,
    maxWidth: 18,
    alignItems: 'center',
  },
  barTrack: {
    width: '100%',
    height: 110,
    borderRadius: 8,
    backgroundColor: colors.border,
    overflow: 'hidden',
    justifyContent: 'flex-end',
    alignItems: 'stretch',
  },
  barFill: {
    width: '100%',
    borderTopLeftRadius: 8,
    borderTopRightRadius: 8,
  },
  tick: {
    fontSize: 9,
    color: colors.muted,
    textAlign: 'center',
  },
  tickRow: {
    flexDirection: 'row',
    paddingHorizontal: 4,
    marginTop: 2,
  },
  tickSlot: {
    flex: 1,
    minWidth: 0,
  },
  selected: {
    fontSize: 13,
    fontWeight: '700',
    color: colors.text,
    lineHeight: 18,
  },
  hint: {
    fontSize: 12,
    color: colors.muted,
  },
  lineArea: {
    height: 140,
    borderRadius: radius.input,
    backgroundColor: colors.lavender,
    overflow: 'hidden',
    position: 'relative',
    marginTop: 4,
    paddingHorizontal: 6,
  },
  lineGuide: {
    position: 'absolute',
    left: 12,
    right: 12,
    top: '50%',
    height: StyleSheet.hairlineWidth,
    backgroundColor: colors.border,
  },
  dotHit: {
    position: 'absolute',
    width: 18,
    height: 18,
    marginLeft: -9,
    marginBottom: -9,
    alignItems: 'center',
    justifyContent: 'flex-end',
  },
  stem: {
    position: 'absolute',
    bottom: 14,
    width: 2,
    backgroundColor: colors.focus,
    opacity: 0.35,
  },
  dot: {
    width: 8,
    height: 8,
    borderRadius: 999,
    backgroundColor: colors.focus,
    borderWidth: 2,
    borderColor: colors.white,
    zIndex: 2,
  },
  dotActive: {
    width: 12,
    height: 12,
    backgroundColor: colors.buttonText,
  },
  legendRow: {
    flexDirection: 'row',
    flexWrap: 'wrap',
    gap: 10,
  },
  legendItem: {
    fontSize: 12,
    color: colors.muted,
  },
  targetMark: {
    position: 'absolute',
    left: 0,
    right: 0,
    height: 2,
    backgroundColor: colors.buttonText,
    opacity: 0.55,
  },
});
