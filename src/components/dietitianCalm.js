import Ionicons from '@expo/vector-icons/Ionicons';
import { Pressable, StyleSheet, Text, TextInput, View } from 'react-native';
import { IconBadge, TONES } from './modern';
import { font, ui } from '../theme';

// Shared pieces for the dietitian pages (2026-12-23, calm tiles style like Home):
// a letter avatar, a white list group with dividers, a colored date square and a search field.

const AVATAR_TONES = ['sage', 'blush', 'mist', 'lavender', 'sand'];

export function initialsOf(name) {
  const parts = String(name || '').trim().split(/\s+/).filter(Boolean);
  if (parts.length === 0) return '?';
  return (parts[0][0] + (parts.length > 1 ? parts[parts.length - 1][0] : '')).toUpperCase();
}

// "MaintainWeight" -> "Maintain weight", "lightly_active" -> "Lightly active".
export function readable(value) {
  if (value == null || value === '') return null;
  const text = String(value)
    .replace(/[_-]+/g, ' ')
    .replace(/([a-z])([A-Z])/g, '$1 $2')
    .trim()
    .toLowerCase();
  return text ? text[0].toUpperCase() + text.slice(1) : null;
}

export function Avatar({ name, index = 0, size = 42 }) {
  const tone = TONES[AVATAR_TONES[Math.abs(index) % AVATAR_TONES.length]];
  return (
    <View style={[styles.avatar, { width: size, height: size, borderRadius: size / 2, backgroundColor: tone.bg }]}>
      <Text style={[styles.avatarText, { color: tone.ink, fontSize: size * 0.36 }]}>{initialsOf(name)}</Text>
    </View>
  );
}

// White rounded card holding rows, with a thin line between them.
export function Group({ children }) {
  const rows = (Array.isArray(children) ? children : [children]).flat().filter(Boolean);
  return (
    <View style={styles.group}>
      {rows.map((row, index) => (
        <View key={row.key ?? index}>
          {index ? <View style={styles.divider} /> : null}
          {row}
        </View>
      ))}
    </View>
  );
}

export function Row({ left, iconName, tone = 'sage', title, subtitle, right, onPress, disabled, accessibilityLabel }) {
  const body = (
    <>
      {left ?? (iconName ? <IconBadge iconName={iconName} tone={tone} size={36} /> : null)}
      <View style={styles.grow}>
        <Text style={styles.rowTitle} numberOfLines={1}>{title}</Text>
        {subtitle ? <Text style={styles.rowSub} numberOfLines={2}>{subtitle}</Text> : null}
      </View>
      {right !== undefined ? right : onPress ? <Ionicons name="chevron-forward" size={18} color={ui.faint} /> : null}
    </>
  );
  if (!onPress) return <View style={styles.row}>{body}</View>;
  return (
    <Pressable
      accessibilityRole="button"
      accessibilityLabel={accessibilityLabel}
      disabled={disabled}
      onPress={onPress}
      style={({ pressed }) => [styles.row, pressed && styles.pressed]}
    >
      {body}
    </Pressable>
  );
}

export function DateSquare({ value, tone = 'lavender' }) {
  const colors = TONES[tone] ?? TONES.lavender;
  const date = value ? new Date(value) : null;
  const ok = date && !Number.isNaN(date.getTime());
  return (
    <View style={[styles.date, { backgroundColor: colors.bg }]}>
      <Text style={[styles.dateDay, { color: colors.ink }]}>{ok ? date.getDate() : '—'}</Text>
      {ok ? <Text style={[styles.dateMonth, { color: colors.ink }]}>{date.toLocaleDateString(undefined, { month: 'short' })}</Text> : null}
    </View>
  );
}

export function timeRange(startsAt, endsAt) {
  const fmt = (value) => {
    const date = value ? new Date(value) : null;
    if (!date || Number.isNaN(date.getTime())) return null;
    return date.toLocaleTimeString(undefined, { hour: 'numeric', minute: '2-digit' });
  };
  return [fmt(startsAt), fmt(endsAt)].filter(Boolean).join(' – ') || '—';
}

export function dayLabel(value) {
  const date = value ? new Date(value) : null;
  if (!date || Number.isNaN(date.getTime())) return '—';
  return date.toLocaleDateString(undefined, { weekday: 'short', month: 'short', day: 'numeric' });
}

export function SearchField({ value, onChangeText, onSubmit, onClear, placeholder }) {
  return (
    <View style={styles.search}>
      <Ionicons name="search" size={16} color={ui.muted} />
      <TextInput
        accessibilityLabel={placeholder}
        value={value}
        onChangeText={onChangeText}
        placeholder={placeholder}
        placeholderTextColor={ui.muted}
        returnKeyType="search"
        onSubmitEditing={onSubmit}
        style={styles.searchInput}
      />
      {value ? (
        <Pressable accessibilityRole="button" accessibilityLabel="Clear search" hitSlop={8} onPress={onClear}>
          <Ionicons name="close-circle" size={18} color={ui.muted} />
        </Pressable>
      ) : null}
    </View>
  );
}

// Small round button for a top bar (refresh, edit).
export function RoundIcon({ iconName, onPress, accessibilityLabel, disabled }) {
  return (
    <Pressable
      accessibilityRole="button"
      accessibilityLabel={accessibilityLabel}
      onPress={onPress}
      disabled={disabled}
      hitSlop={6}
      style={({ pressed }) => [styles.round, pressed && styles.pressed, disabled && { opacity: 0.4 }]}
    >
      <Ionicons name={iconName} size={18} color={ui.ink} />
    </Pressable>
  );
}

export const dietitianStyles = StyleSheet.create({
  section: { fontFamily: font.bold, fontSize: 17, color: ui.ink, letterSpacing: -0.3 },
  sectionRow: { flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between' },
  muted: { fontFamily: font.regular, fontSize: 13, lineHeight: 19, color: ui.inkSoft },
  tiny: { fontFamily: font.regular, fontSize: 12, lineHeight: 17, color: ui.muted },
  error: { fontFamily: font.medium, fontSize: 12, color: '#B23A3A' },
  center: { paddingVertical: 40, alignItems: 'center' },
  empty: { alignItems: 'center', gap: 6, paddingVertical: 28, paddingHorizontal: 12 },
  emptyTitle: { fontFamily: font.semibold, fontSize: 15, color: ui.ink, textAlign: 'center' },
  link: { alignSelf: 'center', paddingVertical: 10 },
  linkText: { fontFamily: font.semibold, fontSize: 14, color: ui.inkSoft },
  dangerText: { fontFamily: font.semibold, fontSize: 14, color: '#B23A3A' },
  smallPill: { backgroundColor: ui.ink, borderRadius: 999, paddingVertical: 7, paddingHorizontal: 14 },
  smallPillText: { fontFamily: font.semibold, fontSize: 12, color: ui.card },
  pressed: { opacity: 0.8 },
});

const styles = StyleSheet.create({
  avatar: { alignItems: 'center', justifyContent: 'center' },
  avatarText: { fontFamily: font.bold },
  group: { backgroundColor: ui.card, borderRadius: 20, borderWidth: 1, borderColor: ui.line, paddingHorizontal: 12 },
  divider: { height: 1, backgroundColor: ui.line },
  row: { flexDirection: 'row', alignItems: 'center', gap: 12, paddingVertical: 11 },
  grow: { flex: 1, gap: 1 },
  rowTitle: { fontFamily: font.semibold, fontSize: 14, color: ui.ink },
  rowSub: { fontFamily: font.regular, fontSize: 12, lineHeight: 17, color: ui.inkSoft },
  pressed: { opacity: 0.8 },
  date: { width: 46, height: 50, borderRadius: 14, alignItems: 'center', justifyContent: 'center' },
  dateDay: { fontFamily: font.bold, fontSize: 18, lineHeight: 21 },
  dateMonth: { fontFamily: font.medium, fontSize: 11 },
  search: { flexDirection: 'row', alignItems: 'center', gap: 10, backgroundColor: ui.card, borderRadius: 999, borderWidth: 1, borderColor: ui.line, paddingHorizontal: 16 },
  searchInput: { flex: 1, paddingVertical: 11, fontFamily: font.regular, fontSize: 14, color: ui.ink },
  round: { width: 40, height: 40, borderRadius: 20, backgroundColor: ui.card, borderWidth: 1, borderColor: ui.line, alignItems: 'center', justifyContent: 'center' },
});
