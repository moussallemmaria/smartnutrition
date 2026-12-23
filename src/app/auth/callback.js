import { router, useLocalSearchParams, useGlobalSearchParams } from 'expo-router';
import { useEffect, useRef, useState } from 'react';
import { ActivityIndicator, StyleSheet, Text, View } from 'react-native';
import { AUTH_COLORS, AUTH_FONTS, AUTH_ROUTES } from '../../lib/authUi';
import { completeOAuthCallback } from '../../lib/oauthClient';
import { oauthRedirectUri } from '../../lib/oauthCallback';
import { saveSession } from '../../session';

// Linking and FR-004 deletion re-authentication both start from Profile.
const returnsToProfile = (mode) => mode === 'link' || mode === 'reauth';

/**
 * Deep-link landing for smartnutrition://auth/callback
 * Exchanges the authorization code; never reads tokens from the URL.
 */
export default function AuthCallback() {
  const params = useLocalSearchParams();
  const globalParams = useGlobalSearchParams();
  const ran = useRef(false);
  const [message, setMessage] = useState('Finishing sign-in…');

  useEffect(() => {
    if (ran.current) return;
    ran.current = true;

    (async () => {
      const merged = { ...globalParams, ...params };
      const query = new URLSearchParams();
      for (const [key, value] of Object.entries(merged)) {
        if (value == null) continue;
        const text = Array.isArray(value) ? value[0] : String(value);
        // Never forward token-like keys into exchange.
        if (/token/i.test(key)) continue;
        query.set(key, text);
      }
      const url = `${oauthRedirectUri()}?${query.toString()}`;
      const result = await completeOAuthCallback(url);
      if (result.ok && result.session) {
        await saveSession(result.session);
        router.replace(returnsToProfile(result.mode) ? '/profile' : AUTH_ROUTES.home);
        return;
      }
      if (result.alreadyHandled) {
        // Browser return path already consumed the single-use pending material.
        router.replace(returnsToProfile(result.mode) ? '/profile' : AUTH_ROUTES.signIn);
        return;
      }
      setMessage(result.title || 'Sign-in could not be completed.');
      setTimeout(() => {
        router.replace(returnsToProfile(result.mode) ? '/profile' : AUTH_ROUTES.signIn);
      }, 1200);
    })();
  }, [params, globalParams]);

  return (
    <View style={styles.root}>
      <ActivityIndicator color={AUTH_COLORS.charcoal} />
      <Text style={styles.text}>{message}</Text>
    </View>
  );
}

const styles = StyleSheet.create({
  root: {
    flex: 1,
    alignItems: 'center',
    justifyContent: 'center',
    backgroundColor: AUTH_COLORS.background,
    gap: 14,
    paddingHorizontal: 28,
  },
  text: {
    fontFamily: AUTH_FONTS.medium,
    fontSize: 15,
    color: AUTH_COLORS.muted,
    textAlign: 'center',
  },
});
