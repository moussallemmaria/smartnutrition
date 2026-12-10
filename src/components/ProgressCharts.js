import { useMemo, useState } from 'react';
import { Pressable, StyleSheet, Text, View } from 'react-native';
import { linePositions, slotBarHeights, slotCenterPercent } from '../lib/progressVisualization';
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

const TICK_WIDTH = 36;

// Day slots share one width, so the column for day i is centered at slotCenterPercent(i, n)
// in bars, ticks and line points alike.
function slotDensity(count) {
  if (count > 45) return { colPadding: 0.5, trackRadius: 2 };
  if (count > 14) return { colPadding: 1, trackRadius: 4 };
  return { colPadding: 3, trackRadius: 8 };
}

function TickLabels({ slots, inset = 4 }) {
  if (!Array.isArray(slots) || slots.length === 0) return null;
  const last = slots.length - 1;
  return (
    <View style={[styles.tickWrap, { paddingHorizontal: inset }]}>
      <View style={styles.tickRow}>
        {slots.map((slot, index) => {
          if (!slot.showLabel) return null;
          const edge = index === 0 ? styles.tickFirst : index === last ? styles.tickLast : null;
          return (
            <Text
              key={`tick-${slot.key}`}
              numberOfLines={1}
              style={[
                styles.tick,
                edge || { left: `${slotCenterPercent(index, slots.length)}%`, marginLeft: -TICK_WIDTH / 2 },
              ]}
            >
              {slot.label}
            </Text>
          );
        })}
      </View>
    </View>
  );
}

// Columns for a date axis. Days without a record stay as empty gaps (not pressable, no fill).
function DaySlots({ slots, selectedKey, onSelect, accessibilityFor, renderTrack }) {
  const { colPadding, trackRadius } = slotDensity(slots.length);
  return (
    <View style={styles.barChart}>
      {slots.map((slot) => {
        if (!slot.point) {
          return <View key={slot.key} style={[styles.barCol, { paddingHorizontal: colPadding }]} />;
        }
        const active = slot.key === selectedKey;
        return (
          <Pressable
            key={slot.key}
            accessibilityRole="button"
            accessibilityLabel={accessibilityFor(slot.point)}
            onPress={() => onSelect(active ? null : slot.key)}
            style={[styles.barCol, { paddingHorizontal: colPadding }]}
          >
            <View style={[styles.barTrack, { borderRadius: trackRadius }]}>
              {renderTrack(slot, active)}
            </View>
          </Pressable>
        );
      })}
    </View>
  );
}

function selectedPoint(slots, selectedKey) {
  const slot = (slots || []).find((item) => item.key === selectedKey && item.point);
  return slot ? slot.point : null;
}

export function BarHistoryChart({
  title,
  subtitle,
  state,
  accent = colors.focus,
  formatValue,
}) {
  const [selectedKey, setSelectedKey] = useState(null);
  const slots = useMemo(
    () => (state?.kind === 'series' && Array.isArray(state.slots) ? slotBarHeights(state.slots) : []),
    [state],
  );
  const selected = selectedPoint(slots, selectedKey);

  return (
    <ChartShell title={title} subtitle={subtitle}>
      <EmptyOrSingle state={state} formatValue={formatValue} />
      {slots.length ? (
        <>
          <DaySlots
            slots={slots}
            selectedKey={selectedKey}
            onSelect={setSelectedKey}
            accessibilityFor={(point) => `${point.date} ${point.value} ${point.unit || ''}`}
            renderTrack={(slot, active) => (
              <View
                style={[
                  styles.barFill,
                  {
                    height: `${slot.heightPercent}%`,
                    backgroundColor: accent,
                    opacity: active ? 1 : 0.85,
                  },
                ]}
              />
            )}
          />
          <TickLabels slots={slots} />
          <SelectedValue selected={selected} formatValue={formatValue} />
          <Text style={styles.hint}>Tap a bar to inspect the recorded value. Empty days stay blank.</Text>
        </>
      ) : null}
    </ChartShell>
  );
}

export function WeightTrendChart({ state, formatValue }) {
  const [selectedKey, setSelectedKey] = useState(null);
  const slots = state?.kind === 'series' && Array.isArray(state.slots) ? state.slots : [];
  const dots = useMemo(
    () => (state?.kind === 'series'
      ? linePositions(state.points, { axis: slots.map((slot) => slot.date) })
      : []),
    [state, slots],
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
          <TickLabels slots={slots.length ? slots : dots} inset={0} />
          <SelectedValue selected={selected} formatValue={formatValue} />
          <Text style={styles.hint}>Tap a point to inspect the recorded weight.</Text>
        </>
      ) : null}
    </ChartShell>
  );
}

export function AdherenceStackChart({ state }) {
  const [selectedKey, setSelectedKey] = useState(null);
  const hasDays = state?.kind === 'series' || state?.kind === 'single';
  const slots = hasDays && Array.isArray(state.slots) ? state.slots : [];
  const max = Math.max(...(hasDays ? state.points : []).map((item) => item.total), 1);
  const selected = selectedPoint(slots, selectedKey);

  return (
    <ChartShell title="Meal adherence" subtitle="Completed · skipped · planned (not selected-as-completed)">
      <EmptyOrSingle
        state={state?.kind === 'empty' ? state : null}
        formatValue={(value) => `${value} slot${value === 1 ? '' : 's'}`}
      />
      {slots.length ? (
        <>
          <DaySlots
            slots={slots}
            selectedKey={selectedKey}
            onSelect={setSelectedKey}
            accessibilityFor={(item) => `${item.date} ${item.completed} completed ${item.skipped} skipped ${item.planned} planned`}
            renderTrack={({ point: item }, active) => (
              <>
                <View style={{ height: `${(item.planned / max) * 100}%`, width: '100%', backgroundColor: colors.peach, opacity: active ? 1 : 0.9 }} />
                <View style={{ height: `${(item.skipped / max) * 100}%`, width: '100%', backgroundColor: colors.pink, opacity: active ? 1 : 0.9 }} />
                <View style={{ height: `${(item.completed / max) * 100}%`, width: '100%', backgroundColor: colors.green, opacity: active ? 1 : 0.9 }} />
              </>
            )}
          />
          <TickLabels slots={slots} />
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
  const hasDays = state?.kind === 'series' || state?.kind === 'single';
  const points = hasDays ? state.points : [];
  const slots = hasDays && Array.isArray(state.slots) ? state.slots : [];
  const max = Math.max(
    ...points.map((item) => Math.max(Number(item.value) || 0, Number(item.target) || 0)),
    1,
  );
  const selected = selectedPoint(slots, selectedKey);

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
      {slots.length ? (
        <>
          <DaySlots
            slots={slots}
            selectedKey={selectedKey}
            onSelect={setSelectedKey}
            accessibilityFor={(item) => `${item.date} ${item.value} ml${item.target != null ? ` target ${item.target}` : ''}`}
            renderTrack={({ point: item }, active) => {
              const intakeH = ((Number(item.value) || 0) / max) * 100;
              const targetH = item.target != null ? (Number(item.target) / max) * 100 : null;
              return (
                <>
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
                </>
              );
            }}
          />
          <TickLabels slots={slots} />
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
    minHeight: 140,
    paddingTop: 8,
    paddingHorizontal: 4,
  },
  barCol: {
    flex: 1,
    minWidth: 0,
    alignItems: 'center',
  },
  barTrack: {
    width: '100%',
    maxWidth: 18,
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
    position: 'absolute',
    top: 0,
    width: TICK_WIDTH,
    fontSize: 9,
    color: colors.muted,
    textAlign: 'center',
  },
  tickFirst: {
    left: 0,
    textAlign: 'left',
  },
  tickLast: {
    right: 0,
    textAlign: 'right',
  },
  tickWrap: {
    marginTop: 2,
  },
  tickRow: {
    position: 'relative',
    height: 14,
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
