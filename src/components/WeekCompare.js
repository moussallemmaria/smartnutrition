import Ionicons from '@expo/vector-icons/Ionicons';
import { StyleSheet, Text, View } from 'react-native';
import { TONES } from './modern';
import { font, ui } from '../theme';

// One card of the week comparison: the previous period in grey, the current one in bold,
// and a change badge (green when the change is good, neutral when it depends on the goal).
export function CompareRow({ row, compact = false, previousLabel, currentLabel }) {
  const tone = TONES[row.tone];
  const changeColor = row.good === true ? TONES.sage.ink : row.good === false ? TONES.blush.ink : ui.inkSoft;
  return (
    <View
      style={[styles.row, compact && styles.rowCompact]}
      accessible
      accessibilityLabel={`${row.label}: ${previousLabel} ${row.before}, ${currentLabel} ${row.after} ${row.unit}${row.change ? `, change ${row.change}` : ''}`}
    >
      <View style={styles.rowHead}>
        <View style={[styles.icon, { backgroundColor: tone.bg }]}>
          <Ionicons name={row.icon} size={16} color={tone.ink} />
        </View>
        <Text style={styles.rowTitle}>{row.label}</Text>
        {row.change ? (
          <View style={[styles.change, row.good === true ? styles.changeGood : row.good === false ? styles.changeBad : null]}>
            {row.direction ? (
              <Ionicons name={row.direction < 0 ? 'arrow-down' : 'arrow-up'} size={12} color={changeColor} />
            ) : null}
            <Text style={[styles.changeText, { color: changeColor }]}>{row.change}</Text>
          </View>
        ) : null}
      </View>
      <View style={styles.pair}>
        <View style={styles.side}>
          <Text style={styles.tiny}>{previousLabel}</Text>
          <Text style={[styles.value, styles.valueMuted, compact && styles.valueCompact]}>
            {row.before} {row.before !== '—' ? <Text style={styles.unit}>{row.unit}</Text> : null}
          </Text>
          {compact ? null : (
            <View style={styles.track}>
              <View style={[styles.fill, { width: `${row.beforeFraction * 100}%`, backgroundColor: ui.lineStrong }]} />
            </View>
          )}
        </View>
        <View style={styles.side}>
          <Text style={styles.tiny}>{currentLabel}</Text>
          <Text style={[styles.value, compact && styles.valueCompact]}>
            {row.after} {row.after !== '—' ? <Text style={styles.unit}>{row.unit}</Text> : null}
          </Text>
          {compact ? null : (
            <View style={styles.track}>
              <View style={[styles.fill, { width: `${row.afterFraction * 100}%`, backgroundColor: tone.ink }]} />
            </View>
          )}
        </View>
      </View>
    </View>
  );
}

// "Last week / This week" or "Previous 30 days / Last 30 days".
export function compareLabels(days) {
  return Number(days) === 7
    ? { previousLabel: 'Last week', currentLabel: 'This week' }
    : { previousLabel: `Previous ${days} days`, currentLabel: `Last ${days} days` };
}

const styles = StyleSheet.create({
  row: { backgroundColor: ui.card, borderRadius: 20, borderWidth: 1, borderColor: ui.line, padding: 12, gap: 10 },
  rowCompact: { paddingVertical: 8, gap: 4 },
  rowHead: { flexDirection: 'row', alignItems: 'center', gap: 10 },
  icon: { width: 30, height: 30, borderRadius: 15, alignItems: 'center', justifyContent: 'center' },
  rowTitle: { flex: 1, fontFamily: font.semibold, fontSize: 15, color: ui.ink },
  change: { flexDirection: 'row', alignItems: 'center', gap: 3, borderRadius: 999, paddingVertical: 4, paddingHorizontal: 9, backgroundColor: ui.line },
  changeGood: { backgroundColor: ui.sage },
  changeBad: { backgroundColor: ui.blush },
  changeText: { fontFamily: font.semibold, fontSize: 12 },
  pair: { flexDirection: 'row', gap: 12 },
  side: { flex: 1, gap: 3 },
  tiny: { fontFamily: font.regular, fontSize: 11, color: ui.muted },
  value: { fontFamily: font.bold, fontSize: 19, color: ui.ink },
  valueMuted: { color: ui.muted },
  valueCompact: { fontSize: 17 },
  unit: { fontFamily: font.regular, fontSize: 11, color: ui.inkSoft },
  track: { height: 6, borderRadius: 3, backgroundColor: ui.line, overflow: 'hidden' },
  fill: { height: 6, borderRadius: 3 },
});
