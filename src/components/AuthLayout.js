import {
  Poppins_400Regular,
  Poppins_500Medium,
  Poppins_600SemiBold,
  Poppins_700Bold,
  useFonts,
} from '@expo-google-fonts/poppins';
import Ionicons from '@expo/vector-icons/Ionicons';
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
import { AUTH_COLORS, AUTH_COPY, AUTH_FONTS, AUTH_RADIUS } from '../lib/authUi';
import { ButterYellowAtmosphere } from './ButterYellowAtmosphere';
import { GlassSurface } from './GlassSurface';
import { ui } from '../theme';

/**
 * Shared authentication layout for Sign Up and Sign In.
 * Warm pastel atmosphere + soft glass — continuous with Intro Splash / Get Started.
 */
export function AuthLayout({ title, subtitle, children, compact = false }) {
  const { height } = useWindowDimensions();
  const short = height < 720;
  const goBack = () => (router.canGoBack() ? router.back() : router.replace('/welcome'));
  const [fontsLoaded] = useFonts({
    Poppins_400Regular,
    Poppins_500Medium,
    Poppins_600SemiBold,
    Poppins_700Bold,
  });

  if (!fontsLoaded) {
    return (
      <View style={[styles.root, styles.loadingRoot]}>
        <StatusBar style="dark" />
        <ButterYellowAtmosphere />
        <ActivityIndicator color={AUTH_COLORS.charcoal} />
      </View>
    );
  }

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
              <AuthFoodTiles short={short} />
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

// 2026-12-08: a row of four colored meal tiles (like Home) above the form, for a little color.
const FOOD_TILES = [
  { key: 'breakfast', iconName: 'cafe-outline', bg: ui.sand, ink: ui.sandInk },
  { key: 'lunch', iconName: 'leaf-outline', bg: ui.sage, ink: ui.sageInk },
  { key: 'dinner', iconName: 'restaurant-outline', bg: ui.lavender, ink: ui.lavenderInk },
  { key: 'water', iconName: 'water-outline', bg: ui.mist, ink: ui.mistInk },
];

function AuthFoodTiles({ short }) {
  return (
    <View style={styles.foodTiles} accessibilityElementsHidden importantForAccessibility="no-hide-descendants">
      {FOOD_TILES.map((tile) => (
        <View key={tile.key} style={[styles.foodTile, short && styles.foodTileShort, { backgroundColor: tile.bg }]}>
          <Ionicons name={tile.iconName} size={short ? 18 : 22} color={tile.ink} />
        </View>
      ))}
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
          <View style={styles.markCore} />
          <View style={styles.markLeaf} />
        </View>
        <Text style={styles.brandText}>{AUTH_COPY.brand}</Text>
      </View>
      <View style={styles.headerSpacer} />
    </View>
  );
}

export const AuthTextField = forwardRef(function AuthTextField(
  { label, error, hint, style, secureTextEntry, ...inputProps },
  ref,
) {
  const [focused, setFocused] = useState(false);
  const [visible, setVisible] = useState(false);
  const isSecure = Boolean(secureTextEntry);

  return (
    <View style={styles.field}>
      <Text style={styles.label}>{label}</Text>
      <View style={styles.inputWrap}>
        <TextInput
          ref={ref}
          accessibilityLabel={label}
          placeholderTextColor={AUTH_COLORS.placeholder}
          style={[
            styles.input,
            isSecure && styles.inputWithToggle,
            style,
            focused && styles.inputFocused,
            error && styles.inputError,
          ]}
          onFocus={() => setFocused(true)}
          onBlur={() => setFocused(false)}
          secureTextEntry={isSecure && !visible}
          {...inputProps}
        />
        {isSecure ? (
          <Pressable
            onPress={() => setVisible((value) => !value)}
            accessibilityRole="button"
            accessibilityLabel={visible ? 'Hide password' : 'Show password'}
            hitSlop={8}
            style={({ pressed }) => [styles.visibilityToggle, pressed && styles.pressed]}
          >
            <Text style={styles.visibilityToggleText}>{visible ? 'Hide' : 'Show'}</Text>
          </Pressable>
        ) : null}
      </View>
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
  foodTiles: {
    flexDirection: 'row',
    gap: 10,
    marginBottom: 14,
  },
  foodTile: {
    flex: 1,
    height: 56,
    borderRadius: 16,
    alignItems: 'center',
    justifyContent: 'center',
  },
  foodTileShort: {
    height: 44,
    borderRadius: 14,
  },
  root: {
    flex: 1,
    backgroundColor: AUTH_COLORS.background,
  },
  loadingRoot: {
    alignItems: 'center',
    justifyContent: 'center',
  },
  safe: {
    flex: 1,
  },
  content: {
    flexGrow: 1,
    paddingHorizontal: 22,
    paddingTop: 10,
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
    marginTop: 10,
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
    borderColor: AUTH_COLORS.glassBorder,
    backgroundColor: AUTH_COLORS.glassFill,
    alignItems: 'center',
    justifyContent: 'center',
  },
  backButtonText: {
    fontSize: 18,
    fontFamily: AUTH_FONTS.medium,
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
    backgroundColor: AUTH_COLORS.glassFill,
    borderWidth: 1.5,
    borderColor: AUTH_COLORS.glassBorder,
    alignItems: 'center',
    justifyContent: 'center',
  },
  markCore: {
    width: 14,
    height: 14,
    borderRadius: 7,
    backgroundColor: AUTH_COLORS.markCore,
  },
  markLeaf: {
    position: 'absolute',
    top: 6,
    right: 7,
    width: 8,
    height: 10,
    borderRadius: 6,
    backgroundColor: AUTH_COLORS.markLeaf,
    transform: [{ rotate: '28deg' }],
  },
  brandText: {
    fontSize: 16,
    fontFamily: AUTH_FONTS.bold,
    color: AUTH_COLORS.charcoal,
    letterSpacing: -0.2,
  },
  title: {
    fontSize: 28,
    lineHeight: 34,
    fontFamily: AUTH_FONTS.bold,
    color: AUTH_COLORS.charcoal,
    letterSpacing: -0.7,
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
    fontFamily: AUTH_FONTS.regular,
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
    fontFamily: AUTH_FONTS.semibold,
    color: AUTH_COLORS.charcoal,
    marginBottom: 6,
  },
  inputWrap: {
    position: 'relative',
    justifyContent: 'center',
  },
  input: {
    minHeight: 52,
    borderRadius: AUTH_RADIUS.input,
    borderWidth: 1.5,
    borderColor: AUTH_COLORS.inputBorder,
    backgroundColor: AUTH_COLORS.inputSurface,
    paddingHorizontal: 16,
    fontSize: 16,
    fontFamily: AUTH_FONTS.regular,
    color: AUTH_COLORS.charcoal,
  },
  inputWithToggle: {
    paddingRight: 64,
  },
  inputFocused: {
    borderColor: AUTH_COLORS.focus,
    borderWidth: 2,
    backgroundColor: AUTH_COLORS.cream,
    shadowColor: AUTH_COLORS.focusRing,
    shadowOpacity: 0.55,
    shadowRadius: 8,
    shadowOffset: { width: 0, height: 0 },
    elevation: 2,
  },
  inputError: {
    borderColor: AUTH_COLORS.danger,
  },
  visibilityToggle: {
    position: 'absolute',
    right: 14,
    top: 0,
    bottom: 0,
    justifyContent: 'center',
  },
  visibilityToggleText: {
    fontSize: 13,
    fontFamily: AUTH_FONTS.semibold,
    color: AUTH_COLORS.charcoal,
  },
  fieldError: {
    marginTop: 6,
    fontSize: 13,
    fontFamily: AUTH_FONTS.regular,
    color: AUTH_COLORS.danger,
  },
  hint: {
    marginTop: 6,
    fontSize: 13,
    fontFamily: AUTH_FONTS.regular,
    color: AUTH_COLORS.muted,
  },
  primaryButton: {
    minHeight: 54,
    borderRadius: AUTH_RADIUS.button,
    backgroundColor: AUTH_COLORS.primaryButton,
    alignItems: 'center',
    justifyContent: 'center',
    paddingHorizontal: 20,
    marginTop: 6,
    borderWidth: 1.5,
    borderColor: AUTH_COLORS.primaryButton,
    shadowColor: AUTH_COLORS.shadow,
    shadowOpacity: 0.12,
    shadowRadius: 14,
    shadowOffset: { width: 0, height: 8 },
    elevation: 4,
  },
  primaryButtonText: {
    fontSize: 16,
    fontFamily: AUTH_FONTS.bold,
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
    marginTop: 22,
  },
  secondaryPrompt: {
    fontSize: 14,
    fontFamily: AUTH_FONTS.regular,
    color: AUTH_COLORS.muted,
  },
  secondaryAction: {
    fontSize: 14,
    fontFamily: AUTH_FONTS.bold,
    color: AUTH_COLORS.secondaryAction,
    textDecorationLine: 'underline',
    textDecorationColor: AUTH_COLORS.linkAccent,
  },
  message: {
    borderRadius: 16,
    padding: 14,
    marginTop: 16,
  },
  messageTitle: {
    fontSize: 14,
    fontFamily: AUTH_FONTS.semibold,
  },
  messageItem: {
    fontSize: 13,
    fontFamily: AUTH_FONTS.regular,
    marginTop: 4,
  },
});
