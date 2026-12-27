import Ionicons from '@expo/vector-icons/Ionicons';
import { Image, Modal, Pressable, ScrollView, StyleSheet, Text, View } from 'react-native';
import { IconBadge, TONES } from './modern';
import { font, ui } from '../theme';

// Shared pieces for the 2026-12-21 page redesign (Home "calm tiles" style, little scrolling):
// a photo header, small stat tiles, rows with a photo or icon, filter chips and a bottom sheet.

// Title for ScreenShell's modern top bar: <ScreenShell topTitle={<TopTitle>Budget</TopTitle>} />.
export function TopTitle({ children }) {
  return (
    <Text style={styles.topTitle} numberOfLines={1} accessibilityRole="header">
      {children}
    </Text>
  );
}

// Pass `style` (e.g. { flex: 1, minHeight, maxHeight }) instead of a fixed height to let the
// photo take whatever room is left on the screen.
export function PhotoHero({ source, title, subtitle, height = 120, style, children }) {
  return (
    <View style={[styles.hero, style ? null : { height }, style]}>
      {source ? <Image source={source} style={styles.fill} resizeMode="cover" accessibilityIgnoresInvertColors /> : null}
      {title ? (
        <View style={styles.heroLabel}>
          <Text style={styles.heroTitle} numberOfLines={1}>{title}</Text>
          {subtitle ? <Text style={styles.heroSub} numberOfLines={1}>{subtitle}</Text> : null}
        </View>
      ) : null}
      {children}
    </View>
  );
}

export function StatGrid({ children }) {
  return <View style={styles.grid}>{children}</View>;
}

export function StatTile({ tone = 'sage', iconName, label, value, unit, onPress, compact = false }) {
  const colors = TONES[tone] ?? TONES.sage;
  const body = (
    <>
      {iconName && !compact ? <Ionicons name={iconName} size={18} color={colors.ink} /> : null}
      <Text style={[styles.statLabel, { color: colors.ink }]} numberOfLines={1}>{label}</Text>
      <Text style={styles.statValue} numberOfLines={1} adjustsFontSizeToFit>
        {value ?? '—'}
        {unit && value != null && value !== '—' ? <Text style={styles.statUnit}> {unit}</Text> : null}
      </Text>
    </>
  );
  if (!onPress) return <View style={[styles.stat, compact && styles.statCompact, { backgroundColor: colors.bg }]}>{body}</View>;
  return (
    <Pressable
      accessibilityRole="button"
      accessibilityLabel={label}
      onPress={onPress}
      style={({ pressed }) => [styles.stat, { backgroundColor: colors.bg }, pressed && styles.pressed]}
    >
      {body}
    </Pressable>
  );
}

export function CalmRow({ photo, iconName, tone = 'sage', title, subtitle, right, onPress, accessibilityLabel }) {
  const body = (
    <>
      {photo ? (
        <Image source={photo} style={styles.thumb} accessibilityIgnoresInvertColors />
      ) : iconName ? (
        <IconBadge iconName={iconName} tone={tone} size={40} />
      ) : null}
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
      accessibilityLabel={accessibilityLabel ?? title}
      onPress={onPress}
      style={({ pressed }) => [styles.row, pressed && styles.pressed]}
    >
      {body}
    </Pressable>
  );
}

export function Tag({ label, tone = 'sage' }) {
  const colors = TONES[tone] ?? TONES.sage;
  return <Text style={[styles.tag, { backgroundColor: colors.bg, color: colors.ink }]}>{label}</Text>;
}

// Horizontal chips; `value` is the selected one (or an array for several).
export function FilterChips({ options, value, onChange, disabled = false }) {
  const isOn = (option) => (Array.isArray(value) ? value.includes(option.value) : value === option.value);
  return (
    <ScrollView horizontal showsHorizontalScrollIndicator={false} contentContainerStyle={styles.chips} style={styles.chipScroll}>
      {options.map((option) => {
        const on = isOn(option);
        return (
          <Pressable
            key={String(option.value)}
            accessibilityRole="button"
            accessibilityState={{ selected: on, disabled }}
            disabled={disabled}
            onPress={() => onChange(option.value)}
            style={({ pressed }) => [styles.chip, on && styles.chipOn, pressed && styles.pressed]}
          >
            {option.iconName ? <Ionicons name={option.iconName} size={14} color={on ? ui.card : ui.ink} /> : null}
            <Text style={[styles.chipText, on && styles.chipTextOn]} numberOfLines={1}>{option.label}</Text>
          </Pressable>
        );
      })}
    </ScrollView>
  );
}

export function BottomSheet({ visible, title, onClose, children }) {
  return (
    <Modal visible={Boolean(visible)} transparent statusBarTranslucent animationType="slide" onRequestClose={onClose}>
      <View style={styles.sheetWrap}>
        <Pressable style={styles.sheetBackdrop} onPress={onClose} accessibilityRole="button" accessibilityLabel="Close" />
        <View style={styles.sheet} accessibilityViewIsModal onAccessibilityEscape={onClose}>
          <View style={styles.sheetHandle} />
          {title ? <Text style={styles.sheetTitle} accessibilityRole="header">{title}</Text> : null}
          <ScrollView style={styles.sheetScroll} contentContainerStyle={styles.sheetContent}>
            {children}
          </ScrollView>
        </View>
      </View>
    </Modal>
  );
}

export function SoftNote({ iconName = 'sparkles-outline', tone = 'sage', children }) {
  const colors = TONES[tone] ?? TONES.sage;
  return (
    <View style={[styles.note, { backgroundColor: colors.bg }]}>
      <Ionicons name={iconName} size={18} color={colors.ink} />
      <Text style={styles.noteText}>{children}</Text>
    </View>
  );
}

export function Footnote({ children }) {
  return <Text style={styles.footnote}>{children}</Text>;
}

export const calmPageStyles = StyleSheet.create({
  card: { backgroundColor: ui.card, borderRadius: 20, borderWidth: 1, borderColor: ui.line, padding: 14, gap: 4 },
  cardRow: { flexDirection: 'row', alignItems: 'center', gap: 14 },
  cardTitle: { fontFamily: font.bold, fontSize: 16, color: ui.ink },
  muted: { fontFamily: font.regular, fontSize: 13, lineHeight: 19, color: ui.inkSoft },
  section: { fontFamily: font.bold, fontSize: 15, color: ui.ink },
  link: { fontFamily: font.semibold, fontSize: 14, color: ui.sageInk },
  list: { gap: 8 },
  center: { paddingVertical: 60, alignItems: 'center', gap: 12 },
  pressed: { opacity: 0.85 },
});

const styles = StyleSheet.create({
  topTitle: { fontFamily: font.heavy, fontSize: 22, color: ui.ink, letterSpacing: -0.5, lineHeight: 26 },
  fill: { position: 'absolute', top: 0, left: 0, width: '100%', height: '100%' },
  hero: { borderRadius: 24, overflow: 'hidden', backgroundColor: ui.sage },
  heroLabel: { position: 'absolute', left: 12, bottom: 12, maxWidth: '85%', backgroundColor: ui.card, borderRadius: 16, paddingHorizontal: 14, paddingVertical: 8 },
  heroTitle: { fontFamily: font.bold, fontSize: 16, color: ui.ink },
  heroSub: { fontFamily: font.regular, fontSize: 12, color: ui.inkSoft },
  grid: { flexDirection: 'row', flexWrap: 'wrap', gap: 10 },
  stat: { flexBasis: '47%', flexGrow: 1, borderRadius: 20, padding: 14, gap: 2 },
  statCompact: { paddingVertical: 10 },
  statLabel: { fontFamily: font.medium, fontSize: 12 },
  statValue: { fontFamily: font.bold, fontSize: 20, color: ui.ink },
  statUnit: { fontFamily: font.medium, fontSize: 12, color: ui.inkSoft },
  row: { flexDirection: 'row', alignItems: 'center', gap: 12, backgroundColor: ui.card, borderRadius: 16, borderWidth: 1, borderColor: ui.line, padding: 10, minHeight: 60 },
  thumb: { width: 48, height: 48, borderRadius: 12, backgroundColor: ui.sage },
  grow: { flex: 1, minWidth: 0 },
  rowTitle: { fontFamily: font.semibold, fontSize: 15, color: ui.ink },
  rowSub: { fontFamily: font.regular, fontSize: 12, lineHeight: 17, color: ui.inkSoft },
  tag: { fontFamily: font.semibold, fontSize: 12, borderRadius: 999, paddingHorizontal: 10, paddingVertical: 4, overflow: 'hidden' },
  chipScroll: { flexGrow: 0, marginHorizontal: -2 },
  chips: { gap: 8, paddingHorizontal: 2 },
  chip: { flexDirection: 'row', alignItems: 'center', gap: 6, paddingHorizontal: 14, paddingVertical: 8, borderRadius: 999, backgroundColor: ui.card, borderWidth: 1, borderColor: ui.line },
  chipOn: { backgroundColor: ui.ink, borderColor: ui.ink },
  chipText: { fontFamily: font.medium, fontSize: 13, color: ui.ink },
  chipTextOn: { color: ui.card },
  note: { flexDirection: 'row', alignItems: 'center', gap: 10, borderRadius: 16, padding: 12 },
  noteText: { flex: 1, fontFamily: font.medium, fontSize: 13, lineHeight: 19, color: ui.ink },
  footnote: { fontFamily: font.regular, fontSize: 11, lineHeight: 16, color: ui.muted, textAlign: 'center' },
  pressed: { opacity: 0.85 },
  sheetWrap: { flex: 1, justifyContent: 'flex-end' },
  sheetBackdrop: { position: 'absolute', top: 0, right: 0, bottom: 0, left: 0, backgroundColor: 'rgba(27,31,29,0.3)' },
  sheet: { gap: 12, backgroundColor: ui.page, borderTopLeftRadius: 24, borderTopRightRadius: 24, paddingHorizontal: 18, paddingTop: 10, paddingBottom: 24, maxHeight: '80%', width: '100%', maxWidth: 560, alignSelf: 'center' },
  sheetHandle: { alignSelf: 'center', width: 36, height: 4, borderRadius: 2, backgroundColor: ui.lineStrong, marginBottom: 4 },
  sheetTitle: { fontFamily: font.bold, fontSize: 20, color: ui.ink },
  sheetScroll: { flexGrow: 0, flexShrink: 1 },
  sheetContent: { paddingBottom: 8, gap: 8 },
});
