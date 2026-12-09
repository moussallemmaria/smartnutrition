import { router } from 'expo-router';
import { StatusBar } from 'expo-status-bar';
import { useEffect, useRef, useState } from 'react';
import { AccessibilityInfo, StyleSheet, View } from 'react-native';
import { IntroSplash } from '../components/IntroSplash';
import {
  hasIntroPlayedThisSession,
  introHoldMs,
  markIntroPlayed,
  resolveIntroDestination,
} from '../lib/introSplashUi';
import { loadSession } from '../session';
import { ui } from '../theme';

/**
 * Cold-start animated intro. Plays once per app JS session, then routes to
 * /welcome (Get Started) or /home when a session already exists.
 */
export default function IntroEntry() {
  const [reduceMotion, setReduceMotion] = useState(false);
  const navigated = useRef(false);
  const destinationRef = useRef('/welcome');
  const alreadyPlayed = hasIntroPlayedThisSession();

  useEffect(() => {
    let mounted = true;
    AccessibilityInfo.isReduceMotionEnabled?.()
      .then((enabled) => {
        if (mounted) setReduceMotion(Boolean(enabled));
      })
      .catch(() => {});
    const sub = AccessibilityInfo.addEventListener?.('reduceMotionChanged', (enabled) => {
      setReduceMotion(Boolean(enabled));
    });
    return () => {
      mounted = false;
      sub?.remove?.();
    };
  }, []);

  useEffect(() => {
    let cancelled = false;
    loadSession()
      .then((session) => {
        if (!cancelled) destinationRef.current = resolveIntroDestination(session);
      })
      .catch(() => {
        if (!cancelled) destinationRef.current = resolveIntroDestination(null);
      });
    return () => {
      cancelled = true;
    };
  }, []);

  useEffect(() => {
    const hold = introHoldMs(reduceMotion || alreadyPlayed);
    const timer = setTimeout(() => {
      if (navigated.current) return;
      navigated.current = true;
      markIntroPlayed();
      router.replace(destinationRef.current);
    }, hold);

    return () => clearTimeout(timer);
  }, [alreadyPlayed, reduceMotion]);

  return (
    <View style={styles.root}>
      <StatusBar style="dark" />
      <IntroSplash reduceMotion={reduceMotion || alreadyPlayed} alreadyPlayed={alreadyPlayed} />
    </View>
  );
}

const styles = StyleSheet.create({
  // Same calm page color as Home.
  root: {
    flex: 1,
    backgroundColor: ui.page,
  },
});
