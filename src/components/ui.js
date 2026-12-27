import { forwardRef, useState } from 'react';
import { ActivityIndicator, Pressable, StyleSheet, Text, TextInput, View } from 'react-native';
import { colors, radius, ui } from '../theme';
import { calmSheet, useCalm } from './calm';

// Soft pastel blobs standing in for the radial gradients on the web welcome screen.
export function PastelBackdrop() {
  return (
    <View pointerEvents="none" style={StyleSheet.absoluteFill}>
      <View style={[styles.blob, { backgroundColor: colors.yellow, top: -120, left: -110, width: 320, height: 280 }]} />
      <View style={[styles.blob, { backgroundColor: colors.peach, top: -40, right: -130, width: 260, height: 240 }]} />
      <View style={[styles.blob, { backgroundColor: colors.green, bottom: 40, left: -150, width: 280, height: 260 }]} />
      <View style={[styles.blob, { backgroundColor: colors.lavender, bottom: -110, right: -110, width: 260, height: 240 }]} />
    </View>
  );
}

export function Brand() {
  return (
    <View style={styles.brand} accessibilityRole="header">
      <View style={styles.brandmark}>
        <Text style={styles.brandmarkEmoji}>🍐</Text>
      </View>
      <Text style={styles.brandText}>SmartNutrition</Text>
    </View>
  );
}

export function PrimaryButton({ title, onPress, loading = false, disabled = false, showArrow = true }) {
  const calm = useCalm();
  const inactive = disabled || loading;
  return (
    <Pressable
      accessibilityRole="button"
      accessibilityState={{ disabled: inactive, busy: loading }}
      accessibilityLabel={title}
      disabled={inactive}
      onPress={onPress}
      style={({ pressed }) => [
        styles.button,
        styles.buttonPrimary,
        calm && calmStyles.button,
        calm && calmStyles.buttonPrimary,
        pressed && styles.pressed,
        inactive && styles.buttonDisabled,
      ]}
    >
      {loading ? (
        <ActivityIndicator color={calm ? ui.card : colors.buttonText} />
      ) : (
        <Text style={[styles.buttonPrimaryText, calm && calmStyles.buttonPrimaryText]}>
          {title}
          {showArrow && !calm ? '  →' : ''}
        </Text>
      )}
    </Pressable>
  );
}

export function GhostButton({ title, onPress, disabled = false, tint }) {
  const calm = useCalm();
  return (
    <Pressable
      accessibilityRole="button"
      accessibilityLabel={title}
      disabled={disabled}
      onPress={onPress}
      style={({ pressed }) => [
        styles.button,
        tint && !calm ? { backgroundColor: tint } : styles.buttonGhost,
        calm && calmStyles.button,
        calm && calmStyles.buttonGhost,
        pressed && styles.pressed,
        disabled && styles.buttonDisabled,
      ]}
    >
      <Text style={[styles.buttonGhostText, tint && !calm && styles.buttonTintText, calm && calmStyles.buttonGhostText]}>{title}</Text>
    </Pressable>
  );
}

export const Field = forwardRef(function Field({ label, error, hint, style, ...inputProps }, ref) {
  const [focused, setFocused] = useState(false);
  const calm = useCalm();
  return (
    <View style={styles.field}>
      <Text style={[styles.label, calm && calmStyles.label]}>{label}</Text>
      <TextInput
        ref={ref}
        accessibilityLabel={label}
        placeholderTextColor={colors.muted}
        style={[
          styles.input,
          calm && calmStyles.input,
          style,
          focused && (calm ? calmStyles.inputFocused : styles.inputFocused),
          error && (calm ? calmStyles.inputError : styles.inputError),
        ]}
        onFocus={() => setFocused(true)}
        onBlur={() => setFocused(false)}
        {...inputProps}
      />
      {error ? (
        <Text style={[styles.fieldError, calm && calmStyles.fieldError]} accessibilityLiveRegion="polite">
          {error}
        </Text>
      ) : hint ? (
        <Text style={[styles.hint, calm && calmStyles.hint]}>{hint}</Text>
      ) : null}
    </View>
  );
});

const MESSAGE_COLORS = {
  success: { background: colors.green, text: colors.success },
  warning: { background: colors.yellow, text: colors.warning },
  danger: { background: colors.pink, text: colors.danger },
};

const CALM_MESSAGE_COLORS = {
  success: { background: ui.sage, text: ui.sageInk },
  warning: { background: ui.sand, text: ui.sandInk },
  danger: { background: ui.alert, text: ui.alertInk },
};

export function MessageBox({ kind, title, errors = [] }) {
  const calm = useCalm();
  if (!title) return null;
  const colorsFor = calm ? CALM_MESSAGE_COLORS : MESSAGE_COLORS;
  const palette = colorsFor[kind] ?? colorsFor.danger;
  return (
    <View style={[styles.message, calm && calmStyles.message, { backgroundColor: palette.background }]} accessibilityRole="alert" accessibilityLiveRegion="polite">
      <Text style={[styles.messageTitle, calm && calmStyles.messageTitle, { color: palette.text }]}>{title}</Text>
      {errors.map((text) => (
        <Text key={text} style={[styles.messageItem, calm && calmStyles.messageItem, { color: palette.text }]}>
          • {text}
        </Text>
      ))}
    </View>
  );
}

const styles = StyleSheet.create({
  blob: {
    position: 'absolute',
    borderRadius: 999,
    opacity: 0.75,
  },
  brand: {
    flexDirection: 'row',
    alignItems: 'center',
    gap: 10,
  },
  brandmark: {
    width: 36,
    height: 36,
    borderRadius: 12,
    backgroundColor: colors.green,
    alignItems: 'center',
    justifyContent: 'center',
  },
  brandmarkEmoji: {
    fontSize: 18,
  },
  brandText: {
    fontSize: 16,
    fontWeight: '700',
    color: colors.text,
    letterSpacing: -0.2,
  },
  button: {
    minHeight: 54,
    borderRadius: radius.pill,
    alignItems: 'center',
    justifyContent: 'center',
    paddingHorizontal: 24,
  },
  buttonPrimary: {
    backgroundColor: colors.green,
  },
  buttonPrimaryText: {
    color: colors.buttonText,
    fontSize: 16,
    fontWeight: '700',
  },
  buttonDisabled: {
    opacity: 0.6,
  },
  buttonGhost: {
    backgroundColor: colors.white,
    borderWidth: 1,
    borderColor: colors.border,
  },
  buttonGhostText: {
    color: colors.text,
    fontSize: 16,
    fontWeight: '600',
  },
  buttonTintText: {
    color: colors.buttonText,
    fontWeight: '700',
  },
  pressed: {
    transform: [{ scale: 0.98 }],
    opacity: 0.9,
  },
  field: {
    marginBottom: 16,
  },
  label: {
    fontSize: 13,
    fontWeight: '600',
    color: colors.text,
    marginBottom: 6,
  },
  input: {
    minHeight: 50,
    borderRadius: radius.input,
    borderWidth: 1,
    borderColor: colors.inputBorder,
    backgroundColor: colors.white,
    paddingHorizontal: 16,
    fontSize: 16,
    color: colors.text,
  },
  inputFocused: {
    borderColor: colors.focus,
    borderWidth: 2,
  },
  inputError: {
    borderColor: colors.danger,
  },
  fieldError: {
    marginTop: 6,
    fontSize: 13,
    color: colors.danger,
  },
  hint: {
    marginTop: 6,
    fontSize: 13,
    color: colors.muted,
  },
  message: {
    borderRadius: 16,
    padding: 14,
    marginTop: 16,
  },
  messageTitle: {
    fontSize: 14,
    fontWeight: '600',
  },
  messageItem: {
    fontSize: 13,
    marginTop: 4,
  },
});

// Inside the app (modern ScreenShell / StepShell): calm tiles look.
const calmStyles = calmSheet({
  button: { minHeight: 52, paddingHorizontal: 22 },
  buttonPrimary: { backgroundColor: ui.ink },
  buttonPrimaryText: { color: ui.card, fontSize: 15, fontWeight: '600' },
  buttonGhost: { backgroundColor: ui.card, borderWidth: 1, borderColor: ui.line },
  buttonGhostText: { color: ui.ink, fontSize: 15, fontWeight: '600' },
  label: { fontSize: 13, fontWeight: '500', color: ui.inkSoft },
  input: { borderRadius: 14, borderColor: ui.lineStrong, backgroundColor: ui.card, fontSize: 15, color: ui.ink, fontWeight: '400' },
  inputFocused: { borderColor: ui.ink, borderWidth: 1.5 },
  inputError: { borderColor: ui.alertInk },
  fieldError: { fontSize: 13, color: ui.alertInk },
  hint: { fontSize: 13, color: ui.muted },
  message: { borderRadius: 16, marginTop: 0 },
  messageTitle: { fontSize: 14, fontWeight: '600' },
  messageItem: { fontSize: 13 },
});
