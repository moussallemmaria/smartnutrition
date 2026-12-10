import Ionicons from '@expo/vector-icons/Ionicons';
import { useState } from 'react';
import { ActivityIndicator, Image, Pressable, StyleSheet, Text, View } from 'react-native';
import Svg, { Circle } from 'react-native-svg';
import { font, ui, uiRadius } from '../theme';

// Modern "calm tiles" building blocks: big soft tiles for numbers, white rows for
// lists, near-black for the main action. Colors come only from theme.ui.

export const TONES = Object.freeze({
  sage: { bg: ui.sage, ink: ui.sageInk },
  lavender: { bg: ui.lavender, ink: ui.lavenderInk },
  blush: { bg: ui.blush, ink: ui.blushInk },
  sand: { bg: ui.sand, ink: ui.sandInk },
  mist: { bg: ui.mist, ink: ui.mistInk },
  // Icons on white badges use the same dark icon green as the other tones.
  white: { bg: ui.card, ink: ui.muted },
});

const tone = (name) => TONES[name] ?? TONES.white;

export function Tile({ tone: toneName = 'white', style, children, onPress, accessibilityLabel }) {
  const colors = tone(toneName);
  const tileStyle = [
    styles.tile,
    { backgroundColor: colors.bg },
    toneName === 'white' && styles.tileWhite,
    style,
  ];
  if (!onPress) return <View style={tileStyle}>{children}</View>;
  return (
    <Pressable
      accessibilityRole="button"
      accessibilityLabel={accessibilityLabel}
      onPress={onPress}
      style={({ pressed }) => [...tileStyle, pressed && styles.pressed]}
    >
      {children}
    </Pressable>
  );
}

export function TileLabel({ tone: toneName = 'white', children }) {
  return <Text style={[styles.tileLabel, { color: tone(toneName).ink }]}>{children}</Text>;
}

export function BigNumber({ value, unit, size = 30, tone: toneName }) {
  return (
    <Text style={[styles.bigNumber, { fontSize: size, lineHeight: Math.round(size * 1.15) }]}>
      {value}
      {unit ? (
        <Text style={[styles.bigUnit, toneName ? { color: tone(toneName).ink } : null]}> {unit}</Text>
      ) : null}
    </Text>
  );
}

// Progress ring; percent is clamped to 0–100.
export function Ring({ percent = 0, size = 72, stroke = 8, color = ui.sageInk, track = ui.sageTrack, label }) {
  const clamped = Math.max(0, Math.min(100, Number(percent) || 0));
  const radius = (size - stroke) / 2;
  const circumference = 2 * Math.PI * radius;
  return (
    <View style={[styles.ring, { width: size, height: size }]} accessibilityLabel={`${Math.round(clamped)} percent`}>
      {/* The circle is a background layer; the label stays centered in normal layout (robust on iOS). */}
      <Svg width={size} height={size} style={styles.ringSvg}>
        <Circle cx={size / 2} cy={size / 2} r={radius} stroke={track} strokeWidth={stroke} fill="none" />
        {clamped > 0 ? (
          <Circle
            cx={size / 2}
            cy={size / 2}
            r={radius}
            stroke={color}
            strokeWidth={stroke}
            fill="none"
            strokeLinecap="round"
            strokeDasharray={`${(circumference * clamped) / 100} ${circumference}`}
            transform={`rotate(-90 ${size / 2} ${size / 2})`}
          />
        ) : null}
      </Svg>
      {label ? (
        <Text style={styles.ringText} pointerEvents="none">
          {label}
        </Text>
      ) : null}
    </View>
  );
}

export function SectionHeader({ title, actionLabel, onAction }) {
  return (
    <View style={styles.sectionHeader}>
      <Text style={styles.sectionTitle} accessibilityRole="header">
        {title}
      </Text>
      {actionLabel && onAction ? (
        <Pressable accessibilityRole="button" onPress={onAction} hitSlop={8}>
          <Text style={styles.sectionAction}>{actionLabel}</Text>
        </Pressable>
      ) : null}
    </View>
  );
}

// iconName: an Ionicons line icon (preferred); icon: an emoji fallback.
export function IconBadge({ icon, iconName, tone: toneName = 'sand', size = 36 }) {
  const colors = tone(toneName);
  return (
    <View style={[styles.iconBadge, { width: size, height: size, backgroundColor: colors.bg }]}>
      {iconName ? (
        <Ionicons name={iconName} size={Math.round(size * 0.5)} color={colors.ink} />
      ) : (
        <Text style={{ fontSize: Math.round(size * 0.5) }}>{icon}</Text>
      )}
    </View>
  );
}

// A white list row: icon, title and subtitle, and something on the right.
export function MealRow({ icon, iconName, iconTone, photo, title, subtitle, right, onPress, selected = false, accessibilityLabel }) {
  const content = (
    <>
      {photo ? (
        <MealThumb source={photo} />
      ) : icon || iconName ? (
        <IconBadge icon={icon} iconName={iconName} tone={iconTone} />
      ) : null}
      <View style={styles.rowText}>
        <Text style={styles.rowTitle} numberOfLines={1}>
          {title}
        </Text>
        {subtitle ? (
          <Text style={styles.rowSubtitle} numberOfLines={1}>
            {subtitle}
          </Text>
        ) : null}
      </View>
      {right}
    </>
  );
  const rowStyle = [styles.row, selected && styles.rowSelected];
  if (!onPress) return <View style={rowStyle}>{content}</View>;
  return (
    <Pressable
      accessibilityRole="button"
      accessibilityLabel={accessibilityLabel ?? title}
      onPress={onPress}
      style={({ pressed }) => [...rowStyle, pressed && styles.pressed]}
    >
      {content}
    </Pressable>
  );
}

// Rounded square food photo used in meal rows.
export function MealThumb({ source, size = 48 }) {
  return (
    <Image
      source={source}
      resizeMode="cover"
      accessibilityIgnoresInvertColors
      style={[styles.thumb, { width: size, height: size, borderRadius: Math.round(size * 0.28) }]}
    />
  );
}

// Round action button. variant: ink (black +), sage (done check), outline (empty choice).
export function RoundButton({ label = '+', variant = 'ink', size = 32, onPress, accessibilityLabel, disabled = false }) {
  const variantStyle =
    variant === 'sage' ? styles.roundSage : variant === 'outline' ? styles.roundOutline : styles.roundInk;
  const textStyle = variant === 'outline' ? styles.roundTextDark : styles.roundTextLight;
  const body = (
    <View style={[styles.round, { width: size, height: size }, variantStyle]}>
      <Text style={[styles.roundText, { fontSize: Math.round(size * 0.5) }, textStyle]}>{label}</Text>
    </View>
  );
  if (!onPress) return body;
  return (
    <Pressable
      accessibilityRole="button"
      accessibilityLabel={accessibilityLabel}
      accessibilityState={{ disabled }}
      disabled={disabled}
      onPress={onPress}
      hitSlop={6}
      style={({ pressed }) => [disabled && styles.pillDisabled, pressed && styles.pressed]}
    >
      {body}
    </Pressable>
  );
}

export function Chip({ label, tone: toneName = 'sage' }) {
  const colors = tone(toneName);
  return (
    <View style={[styles.chip, { backgroundColor: colors.bg }]}>
      <Text style={[styles.chipText, { color: colors.ink }]}>{label}</Text>
    </View>
  );
}

// The one main action on a screen: a dark pill.
export function PillButton({ title, onPress, loading = false, disabled = false, light = false }) {
  return (
    <Pressable
      accessibilityRole="button"
      accessibilityState={{ disabled: disabled || loading, busy: loading }}
      disabled={disabled || loading}
      onPress={onPress}
      style={({ pressed }) => [
        styles.pill,
        light ? styles.pillLight : styles.pillDark,
        (disabled || loading) && styles.pillDisabled,
        pressed && styles.pressed,
      ]}
    >
      {loading ? (
        <ActivityIndicator color={light ? ui.ink : ui.card} />
      ) : (
        <Text style={[styles.pillText, light ? styles.pillTextDark : styles.pillTextLight]}>{title}</Text>
      )}
    </Pressable>
  );
}

// A quiet one-line note (ⓘ + title). Tapping it shows the details. For disclaimers,
// so warning colors stay for real alerts.
export function InfoNote({ title, details = [] }) {
  const [open, setOpen] = useState(false);
  const lines = details.filter(Boolean);
  const expandable = lines.length > 0;
  return (
    <Pressable
      accessibilityRole={expandable ? 'button' : 'text'}
      accessibilityState={expandable ? { expanded: open } : undefined}
      accessibilityLabel={expandable ? `${title}. ${open ? 'Hide' : 'Show'} details` : title}
      disabled={!expandable}
      onPress={() => setOpen((value) => !value)}
      hitSlop={6}
      style={styles.infoNote}
    >
      <View style={styles.infoHead}>
        <Ionicons name="information-circle-outline" size={16} color={ui.faint} />
        <Text style={styles.infoTitle}>{title}</Text>
        {expandable ? (
          <Ionicons name={open ? 'chevron-up' : 'chevron-down'} size={14} color={ui.faint} />
        ) : null}
      </View>
      {open
        ? lines.map((line) => (
            <Text key={line} style={styles.infoLine}>
              {line}
            </Text>
          ))
        : null}
    </Pressable>
  );
}

// A small secondary action, so each screen keeps one main (dark) button.
export function TextLink({ title, onPress, icon = 'arrow-forward', disabled = false }) {
  return (
    <Pressable
      accessibilityRole="button"
      accessibilityLabel={title}
      accessibilityState={{ disabled }}
      disabled={disabled}
      onPress={onPress}
      hitSlop={8}
      style={({ pressed }) => [styles.textLink, (pressed || disabled) && { opacity: 0.6 }]}
    >
      <Text style={styles.textLinkText}>{title}</Text>
      {icon ? <Ionicons name={icon} size={15} color={ui.sageInk} /> : null}
    </Pressable>
  );
}

export function TextLinks({ children }) {
  return <View style={styles.textLinks}>{children}</View>;
}

// A white card holding rows separated by thin lines (settings-style), with an optional
// small caps label above it.
export function RowGroup({ label, children }) {
  const rows = (Array.isArray(children) ? children : [children]).filter(Boolean);
  return (
    <View style={styles.groupWrap}>
      {label ? <Text style={styles.groupLabel}>{label}</Text> : null}
      <View style={styles.group}>
        {rows.map((row, index) => (
          <View key={row.key ?? index} style={index > 0 && styles.groupDivider}>
            {row}
          </View>
        ))}
      </View>
    </View>
  );
}

// A row with an icon, title and one-line summary. Tapping it shows the details in place;
// tapping again hides them. Used to keep long screens short.
export function FoldRow({ iconName, tone: toneName = 'sage', title, summary, children, defaultOpen = false }) {
  const [open, setOpen] = useState(defaultOpen);
  const colors = tone(toneName);
  return (
    <View>
      <Pressable
        accessibilityRole="button"
        accessibilityState={{ expanded: open }}
        accessibilityLabel={`${title}${summary ? `, ${summary}` : ''}. ${open ? 'Hide' : 'Show'} details`}
        onPress={() => setOpen((value) => !value)}
        style={({ pressed }) => [styles.foldHead, pressed && styles.pressed]}
      >
        <View style={[styles.foldIcon, { backgroundColor: colors.bg }]}>
          <Ionicons name={iconName} size={17} color={colors.ink} />
        </View>
        <View style={styles.rowText}>
          <Text style={styles.rowTitle}>{title}</Text>
          {summary && !open ? (
            <Text style={styles.rowSubtitle} numberOfLines={1}>
              {summary}
            </Text>
          ) : null}
        </View>
        <Ionicons name={open ? 'chevron-up' : 'chevron-down'} size={18} color={ui.faint} />
      </Pressable>
      {open ? <View style={styles.foldBody}>{children}</View> : null}
    </View>
  );
}

// Two or three options in one rounded track; the chosen one is dark.
// `green` gives the selected option the light green (used in the meal choice sheet).
export function PillToggle({ options, value, onChange, disabled = false, green = false }) {
  return (
    <View style={[styles.toggle, green && styles.toggleWhite]} accessibilityRole="tablist">
      {options.map((option) => {
        const selected = option.value === value;
        return (
          <Pressable
            key={String(option.value)}
            accessibilityRole="tab"
            accessibilityState={{ selected, disabled }}
            disabled={disabled}
            onPress={() => {
              if (!selected) onChange(option.value);
            }}
            style={[styles.toggleItem, selected && (green ? styles.toggleItemGreen : styles.toggleItemOn)]}
          >
            <View style={styles.toggleInner}>
              {option.iconName ? (
                <Ionicons name={option.iconName} size={15} color={selected ? (green ? SHEET_ACCENT_INK : ui.card) : ui.muted} />
              ) : null}
              <Text style={[styles.toggleText, selected && styles.toggleTextOn, selected && green && styles.toggleTextGreen]}>{option.label}</Text>
            </View>
          </Pressable>
        );
      })}
    </View>
  );
}

// Meal choice sheet accent (selected toggle, chosen circles, ticks): the soft green of Home's progress card.
export const SHEET_ACCENT = ui.sage;
export const SHEET_ACCENT_INK = ui.sageInk;
export const SHEET_ACCENT_LINE = ui.sageTrack;

const styles = StyleSheet.create({
  pressed: { opacity: 0.85 },
  tile: { borderRadius: uiRadius.tile, padding: 14, gap: 4 },
  tileWhite: { borderWidth: 1, borderColor: ui.line },
  tileLabel: { fontFamily: font.medium, fontSize: 12 },
  bigNumber: { fontFamily: font.bold, color: ui.ink, letterSpacing: -0.8 },
  bigUnit: { fontFamily: font.medium, fontSize: 12, color: ui.muted, letterSpacing: 0 },
  ring: { alignItems: 'center', justifyContent: 'center' },
  ringSvg: { position: 'absolute', top: 0, left: 0 },
  ringText: { fontFamily: font.bold, fontSize: 13, color: ui.ink },
  sectionHeader: {
    flexDirection: 'row',
    alignItems: 'baseline',
    justifyContent: 'space-between',
    marginTop: 10,
  },
  sectionTitle: { fontFamily: font.heavy, fontSize: 19, color: ui.ink, letterSpacing: -0.4 },
  sectionAction: { fontFamily: font.semibold, fontSize: 13, color: ui.sageInk },
  iconBadge: { borderRadius: 11, alignItems: 'center', justifyContent: 'center' },
  row: {
    flexDirection: 'row',
    alignItems: 'center',
    gap: 12,
    backgroundColor: ui.card,
    borderWidth: 1,
    borderColor: ui.line,
    borderRadius: uiRadius.row,
    paddingVertical: 10,
    paddingHorizontal: 12,
  },
  thumb: { backgroundColor: ui.line },
  rowSelected: { borderColor: ui.ink, borderWidth: 1.5 },
  rowText: { flex: 1, gap: 1 },
  rowTitle: { fontFamily: font.semibold, fontSize: 14, color: ui.ink },
  rowSubtitle: { fontFamily: font.regular, fontSize: 12, color: ui.muted },
  round: { borderRadius: uiRadius.pill, alignItems: 'center', justifyContent: 'center' },
  roundInk: { backgroundColor: ui.ink },
  roundSage: { backgroundColor: ui.sageInk },
  roundOutline: { backgroundColor: ui.card, borderWidth: 1.5, borderColor: ui.lineStrong },
  roundText: { fontFamily: font.semibold },
  roundTextLight: { color: ui.card },
  roundTextDark: { color: ui.ink },
  chip: { borderRadius: uiRadius.pill, paddingHorizontal: 10, paddingVertical: 4, alignSelf: 'center' },
  chipText: { fontFamily: font.semibold, fontSize: 11 },
  pill: {
    minHeight: 52,
    borderRadius: uiRadius.pill,
    alignItems: 'center',
    justifyContent: 'center',
    paddingHorizontal: 22,
  },
  pillDark: { backgroundColor: ui.ink },
  pillLight: { backgroundColor: ui.card, borderWidth: 1, borderColor: ui.line },
  pillDisabled: { opacity: 0.5 },
  pillText: { fontFamily: font.semibold, fontSize: 15 },
  pillTextLight: { color: ui.card },
  pillTextDark: { color: ui.ink },
  groupWrap: { gap: 6 },
  groupLabel: {
    fontFamily: font.semibold,
    fontSize: 11,
    color: ui.faint,
    letterSpacing: 0.6,
    textTransform: 'uppercase',
    paddingHorizontal: 4,
  },
  group: {
    backgroundColor: ui.card,
    borderRadius: uiRadius.row,
    borderWidth: 1,
    borderColor: ui.line,
    overflow: 'hidden',
  },
  groupDivider: { borderTopWidth: 1, borderTopColor: ui.line },
  foldHead: { flexDirection: 'row', alignItems: 'center', gap: 12, paddingVertical: 11, paddingHorizontal: 12 },
  foldIcon: { width: 32, height: 32, borderRadius: 10, alignItems: 'center', justifyContent: 'center' },
  foldBody: { paddingLeft: 56, paddingRight: 14, paddingBottom: 12, gap: 4 },
  infoNote: { gap: 6, paddingVertical: 2 },
  infoHead: { flexDirection: 'row', alignItems: 'center', gap: 6 },
  infoTitle: { flexShrink: 1, fontFamily: font.medium, fontSize: 12, color: ui.muted },
  infoLine: { fontFamily: font.regular, fontSize: 12, lineHeight: 17, color: ui.muted, paddingLeft: 22 },
  textLinks: { flexDirection: 'row', flexWrap: 'wrap', justifyContent: 'center', columnGap: 22, rowGap: 10, paddingVertical: 4 },
  textLink: { flexDirection: 'row', alignItems: 'center', gap: 4, paddingVertical: 6 },
  textLinkText: { fontFamily: font.semibold, fontSize: 14, color: ui.sageInk },
  toggle: {
    flexDirection: 'row',
    backgroundColor: ui.line,
    borderRadius: uiRadius.pill,
    padding: 3,
  },
  toggleItem: { flex: 1, borderRadius: uiRadius.pill, paddingVertical: 9, alignItems: 'center' },
  toggleItemOn: { backgroundColor: ui.ink },
  toggleItemGreen: { backgroundColor: SHEET_ACCENT },
  toggleWhite: { backgroundColor: ui.card, borderWidth: 1, borderColor: ui.line },
  toggleInner: { flexDirection: 'row', alignItems: 'center', gap: 6 },
  toggleText: { fontFamily: font.medium, fontSize: 13, color: ui.muted },
  toggleTextOn: { color: ui.card, fontFamily: font.semibold },
  toggleTextGreen: { color: SHEET_ACCENT_INK },
});
