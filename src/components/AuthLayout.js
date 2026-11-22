import { router } from 'expo-router';
import { StatusBar } from 'expo-status-bar';
import { forwardRef, useState } from 'react';
import {
  ActivityIndicator,
  KeyboardAvoidingView,
  Platform,
  Pressable,
  ScrollView,
  StyleSheet,
  Text,
  TextInput,
  View,
  useWindowDimensions,
} from 'react-native';
import { SafeAreaView } from 'react-native-safe-area-context';
import { AUTH_COLORS, AUTH_COPY, AUTH_RADIUS } from '../lib/authUi';
import { ButterYellowAtmosphere } from './ButterYellowAtmosphere';
import { GlassSurface } from './GlassSurface';

/**
 * Shared authentication layout for Sign Up and Sign In.
 * Butter Yellow monochrome atmosphere + glass surface — matches Welcome.
 */
export function AuthLayout({ title, subtitle, children, compact = false }) {
  const { height } = useWindowDimensions();
  const short = height < 720;
  const goBack = () => (router.canGoBack() ? router.back() : router.replace('/'));

  return (
    <View style={styles.root}>
      <StatusBar style="dark" />
      <ButterYellowAtmosphere />
      <SafeAreaView style={styles.safe} edges={['top', 'bottom']}>
        <KeyboardAvoidingView style={styles.safe} behavior={Platform.OS === 'ios' ? 'padding' : undefined}>
          <ScrollView
            contentContainerStyle={[
              styles.content,
              compact && styles.contentCompact,
              short && styles.contentShort,
            ]}
            keyboardShouldPersistTaps="handled"
            keyboardDismissMode={Platform.OS === 'ios' ? 'interactive' : 'on-drag'}
            showsVerticalScrollIndicator={false}
          >
            <View style={styles.outer}>
              <AuthHeader onBack={goBack} />
              <GlassSurface compact={short} style={styles.sheet}>
                <Text style={[styles.title, short && styles.titleShort]} accessibilityRole="header">
                  {title}
                </Text>
                {subtitle ? <Text style={styles.subtitle}>{subtitle}</Text> : null}
                <View style={styles.form}>{children}</View>
              </GlassSurface>
            </View>
          </ScrollView>
        </KeyboardAvoidingView>
      </SafeAreaView>
    </View>
  );
}

export function AuthHeader({ onBack }) {
  return (
    <View style={styles.header}>
      <Pressable
        onPress={onBack}
        accessibilityRole="button"
        accessibilityLabel="Back"
        hitSlop={8}
        style={({ pressed }) => [styles.backButton, pressed && styles.pressed]}
      >
        <Text style={styles.backButtonText}>←</Text>
      </Pressable>
      <View style={styles.brand} accessibilityRole="header">
        <View style={styles.brandmark}>
          <Text style={styles.brandmarkEmoji}>🍐</Text>
        </View>
        <Text style={styles.brandText}>{AUTH_COPY.brand}</Text>
      </View>
      <View style={styles.headerSpacer} />
    </View>
  );
}

export const AuthTextField = forwardRef(function AuthTextField(
  { label, error, hint, style, ...inputProps },
  ref,
) {
  const [focused, setFocused] = useState(false);
  return (
    <View style={styles.field}>
      <Text style={styles.label}>{label}</Text>
      <TextInput
        ref={ref}
        accessibilityLabel={label}
        placeholderTextColor="#A29E98"
        style={[styles.input, style, focused && styles.inputFocused, error && styles.inputError]}
        onFocus={() => setFocused(true)}
        onBlur={() => setFocused(false)}
        {...inputProps}
      />
      {error ? (
        <Text style={styles.fieldError} accessibilityLiveRegion="polite">
          {error}
        </Text>
      ) : hint ? (
        <Text style={styles.hint}>{hint}</Text>
      ) : null}
    </View>
  );
});

export function AuthPrimaryButton({ title, onPress, loading = false, disabled = false }) {
  const inactive = disabled || loading;
  return (
    <Pressable
      accessibilityRole="button"
      accessibilityState={{ disabled: inactive, busy: loading }}
      accessibilityLabel={title}
      disabled={inactive}
      onPress={onPress}
      style={({ pressed }) => [
        styles.primaryButton,
        pressed && styles.pressed,
        inactive && styles.buttonDisabled,
      ]}
    >
      {loading ? (
        <ActivityIndicator color={AUTH_COLORS.buttonText} />
      ) : (
        <Text style={styles.primaryButtonText}>{title}</Text>
      )}
    </Pressable>
  );
}

export function AuthSecondaryAction({ prompt, actionLabel, onPress, disabled = false }) {
  return (
    <View style={styles.secondaryRow}>
      <Text style={styles.secondaryPrompt}>{prompt} </Text>
      <Pressable
        onPress={onPress}
        accessibilityRole="link"
        accessibilityLabel={actionLabel}
        disabled={disabled}
        hitSlop={6}
      >
        <Text style={[styles.secondaryAction, disabled && styles.buttonDisabled]}>{actionLabel}</Text>
      </Pressable>
    </View>
  );
}

const MESSAGE_COLORS = {
  success: { background: AUTH_COLORS.softGreen, text: '#2D5A27' },
  warning: { background: AUTH_COLORS.softYellow, text: '#6B5300' },
  danger: { background: '#FCE5EE', text: AUTH_COLORS.danger },
};

export function AuthErrorMessage({ kind, title, errors = [] }) {
  if (!title) return null;
  const palette = MESSAGE_COLORS[kind] ?? MESSAGE_COLORS.danger;
  return (
    <View
      style={[styles.message, { backgroundColor: palette.background }]}
      accessibilityRole="alert"
      accessibilityLiveRegion="polite"
    >
      <Text style={[styles.messageTitle, { color: palette.text }]}>{title}</Text>
      {errors.map((text) => (
        <Text key={text} style={[styles.messageItem, { color: palette.text }]}>
          • {text}
        </Text>
      ))}
    </View>
  );
}

/** @deprecated Prefer AuthLayout — kept so older imports keep working. */
export function AuthShell(props) {
  return <AuthLayout {...props} />;
}

const styles = StyleSheet.create({
  root: {
    flex: 1,
    backgroundColor: AUTH_COLORS.background,
  },
  safe: {
    flex: 1,
  },
  content: {
    flexGrow: 1,
    paddingHorizontal: 20,
    paddingTop: 8,
    paddingBottom: 28,
  },
  contentCompact: {
    justifyContent: 'center',
    paddingBottom: 20,
  },
  contentShort: {
    paddingTop: 4,
    paddingBottom: 16,
  },
  outer: {
    width: '100%',
    maxWidth: 440,
    alignSelf: 'center',
  },
  sheet: {
    marginTop: 8,
  },
  header: {
    flexDirection: 'row',
    alignItems: 'center',
    justifyContent: 'space-between',
    marginBottom: 18,
  },
  backButton: {
    width: 42,
    height: 42,
    borderRadius: AUTH_RADIUS.control,
    borderWidth: 1,
    borderColor: 'rgba(255, 254, 252, 0.72)',
    backgroundColor: 'rgba(255, 254, 252, 0.55)',
    alignItems: 'center',
    justifyContent: 'center',
  },
  backButtonText: {
    fontSize: 18,
    color: AUTH_COLORS.charcoal,
  },
  headerSpacer: {
    width: 42,
  },
  brand: {
    flexDirection: 'row',
    alignItems: 'center',
    gap: 10,
  },
  brandmark: {
    width: 36,
    height: 36,
    borderRadius: AUTH_RADIUS.brand,
    backgroundColor: 'rgba(255, 254, 252, 0.72)',
    borderWidth: 1,
    borderColor: 'rgba(255, 254, 252, 0.9)',
    alignItems: 'center',
    justifyContent: 'center',
  },
  brandmarkEmoji: {
    fontSize: 18,
  },
  brandText: {
    fontSize: 16,
    fontWeight: '700',
    color: AUTH_COLORS.charcoal,
    letterSpacing: -0.2,
  },
  title: {
    fontSize: 28,
    lineHeight: 34,
    fontWeight: '700',
    color: AUTH_COLORS.charcoal,
    letterSpacing: -0.8,
  },
  titleShort: {
    fontSize: 24,
    lineHeight: 30,
  },
  subtitle: {
    marginTop: 8,
    marginBottom: 22,
    fontSize: 15,
    lineHeight: 22,
    color: AUTH_COLORS.muted,
    maxWidth: 340,
  },
  form: {
    width: '100%',
  },
  field: {
    marginBottom: 14,
  },
  label: {
    fontSize: 13,
    fontWeight: '600',
    color: AUTH_COLORS.charcoal,
    marginBottom: 6,
  },
  input: {
    minHeight: 50,
    borderRadius: AUTH_RADIUS.input,
    borderWidth: 1,
    borderColor: AUTH_COLORS.inputBorder,
    backgroundColor: 'rgba(255, 254, 252, 0.88)',
    paddingHorizontal: 16,
    fontSize: 16,
    color: AUTH_COLORS.charcoal,
  },
  inputFocused: {
    borderColor: AUTH_COLORS.focus,
    borderWidth: 2,
  },
  inputError: {
    borderColor: AUTH_COLORS.danger,
  },
  fieldError: {
    marginTop: 6,
    fontSize: 13,
    color: AUTH_COLORS.danger,
  },
  hint: {
    marginTop: 6,
    fontSize: 13,
    color: AUTH_COLORS.muted,
  },
  primaryButton: {
    minHeight: 52,
    borderRadius: AUTH_RADIUS.button,
    backgroundColor: AUTH_COLORS.primaryButton,
    alignItems: 'center',
    justifyContent: 'center',
    paddingHorizontal: 20,
    marginTop: 4,
  },
  primaryButtonText: {
    fontSize: 16,
    fontWeight: '700',
    color: AUTH_COLORS.buttonText,
  },
  buttonDisabled: {
    opacity: 0.6,
  },
  pressed: {
    opacity: 0.88,
  },
  secondaryRow: {
    flexDirection: 'row',
    flexWrap: 'wrap',
    justifyContent: 'center',
    marginTop: 20,
  },
  secondaryPrompt: {
    fontSize: 14,
    color: AUTH_COLORS.muted,
  },
  secondaryAction: {
    fontSize: 14,
    fontWeight: '700',
    color: AUTH_COLORS.charcoal,
    textDecorationLine: 'underline',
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
