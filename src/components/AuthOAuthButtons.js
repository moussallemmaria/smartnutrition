import { ActivityIndicator, Pressable, StyleSheet, Text, View } from 'react-native';
import { AUTH_COLORS, AUTH_FONTS, AUTH_RADIUS } from '../lib/authUi';
import { OAUTH_PROVIDERS } from '../lib/oauthProviders';

/**
 * Reusable Google OAuth button for Sign In, Sign Up, and Profile linking.
 * Button renders only when Google is certified available (never fake-functional).
 * Pair with AuthOAuthUnavailableNote so missing config shows a diagnostic, not a silent blank.
 */
export function AuthOAuthButtons({
  readiness,
  onGooglePress,
  busy = false,
  mode = 'sign-in',
  linkedProviders = [],
}) {
  const googleReady =
    mode === 'link' ? Boolean(readiness?.google?.linkAvailable) : Boolean(readiness?.google?.available);

  if (!googleReady) {
    return null;
  }

  const linked = new Set((linkedProviders || []).map((p) => String(p).toLowerCase()));
  const googleLabel =
    mode === 'link'
      ? linked.has('google')
        ? 'Google linked'
        : OAUTH_PROVIDERS.google.linkLabel
      : OAUTH_PROVIDERS.google.label;

  return (
    <View style={styles.wrap}>
      <View style={styles.dividerRow}>
        <View style={styles.dividerLine} />
        <Text style={styles.dividerText}>{mode === 'link' ? 'link a provider' : 'or continue with'}</Text>
        <View style={styles.dividerLine} />
      </View>
      <Pressable
        accessibilityRole="button"
        accessibilityLabel={googleLabel}
        disabled={busy || (mode === 'link' && linked.has('google'))}
        onPress={onGooglePress}
        style={({ pressed }) => [
          styles.button,
          (busy || (mode === 'link' && linked.has('google'))) && styles.disabled,
          pressed && styles.pressed,
        ]}
      >
        {busy ? (
          <ActivityIndicator color={AUTH_COLORS.charcoal} />
        ) : (
          <View style={styles.row}>
            <Text style={styles.googleMark}>G</Text>
            <Text style={styles.buttonText}>{googleLabel}</Text>
          </View>
        )}
      </Pressable>
    </View>
  );
}

export function AuthOAuthUnavailableNote({ readiness, mode = 'sign-in' }) {
  const googleReady =
    mode === 'link' ? Boolean(readiness?.google?.linkAvailable) : Boolean(readiness?.google?.available);
  if (googleReady) return null;
  const reason =
    mode === 'link'
      ? readiness?.google?.linkUnavailableReason
      : readiness?.google?.unavailableReason;
  return (
    <Text style={styles.note} accessibilityRole="text">
      {reason ||
        (mode === 'link'
          ? 'Google linking appears here after Manual Linking is enabled on the Auth project and Google is turned on for this environment.'
          : 'Google sign-in appears here once an admin enables it for this environment.')}
    </Text>
  );
}

const styles = StyleSheet.create({
  wrap: {
    marginTop: 8,
    gap: 10,
  },
  dividerRow: {
    flexDirection: 'row',
    alignItems: 'center',
    gap: 10,
    marginBottom: 4,
  },
  dividerLine: {
    flex: 1,
    height: StyleSheet.hairlineWidth,
    backgroundColor: AUTH_COLORS.inputBorder,
  },
  dividerText: {
    fontSize: 12,
    fontFamily: AUTH_FONTS.medium,
    color: AUTH_COLORS.muted,
  },
  button: {
    minHeight: 50,
    borderRadius: AUTH_RADIUS.button,
    borderWidth: 1.5,
    borderColor: AUTH_COLORS.inputBorder,
    backgroundColor: AUTH_COLORS.cream,
    alignItems: 'center',
    justifyContent: 'center',
    paddingHorizontal: 16,
  },
  row: {
    flexDirection: 'row',
    alignItems: 'center',
    gap: 10,
  },
  googleMark: {
    fontSize: 17,
    fontFamily: AUTH_FONTS.semibold,
    color: '#4285F4',
    minWidth: 18,
    textAlign: 'center',
  },
  buttonText: {
    fontSize: 15,
    fontFamily: AUTH_FONTS.semibold,
    color: AUTH_COLORS.charcoal,
  },
  disabled: {
    opacity: 0.55,
  },
  pressed: {
    opacity: 0.9,
    transform: [{ scale: 0.985 }],
  },
  note: {
    marginTop: 10,
    fontSize: 12,
    lineHeight: 17,
    fontFamily: AUTH_FONTS.regular,
    color: AUTH_COLORS.muted,
    textAlign: 'center',
  },
});
