import {
  Poppins_400Regular,
  Poppins_600SemiBold,
  Poppins_700Bold,
  useFonts,
} from '@expo-google-fonts/poppins';
import { router, useLocalSearchParams } from 'expo-router';
import { StatusBar } from 'expo-status-bar';
import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import {
  ActivityIndicator,
  FlatList,
  Pressable,
  StyleSheet,
  Text,
  View,
  useWindowDimensions,
} from 'react-native';
import { SafeAreaView } from 'react-native-safe-area-context';
import { AppIntroductionIllustration } from '../../components/AppIntroductionIllustrations';
import {
  APP_INTRODUCTION_COPY,
  APP_INTRODUCTION_SCREENS,
  APP_INTRODUCTION_TOTAL,
  authenticatedBypassDestination,
  completionDestination,
  isFirstIntroductionScreen,
  normalizeIntroductionDestination,
  primaryButtonLabel,
  resolveContinueAction,
  resolveSkipAction,
  shouldShowIntroduction,
} from '../../lib/appIntroductionUi';
import { ONBOARDING_TOKENS } from '../../lib/onboardingTheme';
import { ui } from '../../theme';
import { loadSession } from '../../session';

/**
 * Five-card introduction before Sign Up / Sign In for unauthenticated users.
 * Replay from Profile returns to Profile and does not alter account data.
 */
export default function AppIntroduction() {
  const { width, height } = useWindowDimensions();
  const params = useLocalSearchParams();
  const replay = params?.mode === 'replay' || params?.replay === '1';
  const next = useMemo(
    () => normalizeIntroductionDestination(params?.next),
    [params?.next],
  );
  const compact = height < 740;
  const narrow = width < 360;
  const listRef = useRef(null);
  const indexRef = useRef(0);
  const finishingRef = useRef(false);
  const [index, setIndex] = useState(0);
  const [ready, setReady] = useState(false);
  const [fontsLoaded] = useFonts({
    Poppins_400Regular,
    Poppins_600SemiBold,
    Poppins_700Bold,
  });

  useEffect(() => {
    let cancelled = false;
    (async () => {
      const session = await loadSession();
      if (cancelled) return;
      const authenticated = Boolean(session?.accessToken);
      if (!shouldShowIntroduction({ authenticated, replay })) {
        router.replace(authenticatedBypassDestination());
        return;
      }
      // Always start at card 1 for a fresh open (no mid-flow persistence).
      indexRef.current = 0;
      setIndex(0);
      setReady(true);
    })();
    return () => {
      cancelled = true;
    };
  }, [replay]);

  const goToIndex = useCallback((nextIndex) => {
    const clamped = Math.max(0, Math.min(APP_INTRODUCTION_TOTAL - 1, nextIndex));
    indexRef.current = clamped;
    setIndex(clamped);
    listRef.current?.scrollToIndex({ index: clamped, animated: true });
  }, []);

  const finish = useCallback(() => {
    if (finishingRef.current) return;
    finishingRef.current = true;
    // No completion flag — unauthenticated launches always show intro again.
    // Replay / finish never clears auth, profile, or meal plans.
    router.replace(completionDestination({ next, replay }));
  }, [next, replay]);

  const onContinue = useCallback(() => {
    const action = resolveContinueAction(indexRef.current);
    if (action.type === 'finish') {
      finish();
      return;
    }
    goToIndex(action.nextIndex);
  }, [finish, goToIndex]);

  const onSkip = useCallback(() => {
    const action = resolveSkipAction(indexRef.current);
    if (action.type === 'finish') {
      finish();
      return;
    }
    goToIndex(action.nextIndex);
  }, [finish, goToIndex]);

  const onBack = useCallback(() => {
    if (isFirstIntroductionScreen(indexRef.current)) return;
    goToIndex(indexRef.current - 1);
  }, [goToIndex]);

  const onMomentumEnd = useCallback(
    (event) => {
      const x = event.nativeEvent.contentOffset.x;
      const page = Math.round(x / width);
      const clamped = Math.max(0, Math.min(APP_INTRODUCTION_TOTAL - 1, page));
      if (clamped === indexRef.current) return;
      indexRef.current = clamped;
      setIndex(clamped);
    },
    [width],
  );

  if (!ready || !fontsLoaded) {
    return (
      <View style={styles.boot}>
        <ActivityIndicator color={ONBOARDING_TOKENS.charcoal} />
      </View>
    );
  }

  const artSize = Math.min(width * 0.72, compact ? 200 : 240);
  const ctaLabel = primaryButtonLabel(index, { next, replay });

  return (
    <View style={styles.root}>
      <StatusBar style="dark" />
      <SafeAreaView style={styles.safe} edges={['top', 'bottom']}>
        <View style={[styles.topBar, { paddingHorizontal: narrow ? 18 : 24 }]}>
          {!isFirstIntroductionScreen(index) ? (
            <Pressable
              accessibilityRole="button"
              accessibilityLabel={APP_INTRODUCTION_COPY.back}
              onPress={onBack}
              hitSlop={12}
              style={({ pressed }) => [styles.topAction, pressed && styles.pressed]}
            >
              <Text style={styles.topActionText}>{APP_INTRODUCTION_COPY.back}</Text>
            </Pressable>
          ) : (
            <View style={styles.topActionSpacer} />
          )}

          <View
            style={styles.progressRow}
            accessibilityRole="text"
            accessibilityLabel={APP_INTRODUCTION_COPY.progressLabel(index, APP_INTRODUCTION_TOTAL)}
          >
            {APP_INTRODUCTION_SCREENS.map((screen, i) => (
              <View
                key={screen.id}
                style={[styles.dot, i === index ? styles.dotActive : styles.dotIdle]}
              />
            ))}
          </View>

          <Pressable
            accessibilityRole="button"
            accessibilityLabel={APP_INTRODUCTION_COPY.skip}
            onPress={onSkip}
            hitSlop={12}
            style={({ pressed }) => [styles.topAction, styles.topActionEnd, pressed && styles.pressed]}
          >
            <Text style={styles.topActionText}>{APP_INTRODUCTION_COPY.skip}</Text>
          </Pressable>
        </View>

        <FlatList
          ref={listRef}
          data={APP_INTRODUCTION_SCREENS}
          keyExtractor={(item) => item.id}
          horizontal
          pagingEnabled
          showsHorizontalScrollIndicator={false}
          bounces={false}
          decelerationRate="fast"
          onMomentumScrollEnd={onMomentumEnd}
          getItemLayout={(_, i) => ({ length: width, offset: width * i, index: i })}
          onScrollToIndexFailed={({ index: failed }) => {
            requestAnimationFrame(() => {
              listRef.current?.scrollToIndex({ index: failed, animated: false });
            });
          }}
          renderItem={({ item }) => (
            <View style={[styles.page, { width, paddingHorizontal: narrow ? 22 : 30 }]}>
              <View style={[styles.illustration, compact && styles.illustrationCompact]}>
                <AppIntroductionIllustration screenId={item.illustration} size={artSize} />
              </View>
              <Text
                style={[styles.heading, compact && styles.headingCompact]}
                accessibilityRole="header"
              >
                {item.heading}
              </Text>
              <Text style={[styles.description, compact && styles.descriptionCompact]}>
                {item.description}
              </Text>
            </View>
          )}
        />

        <View
          style={[
            styles.footer,
            { paddingHorizontal: narrow ? 22 : 30 },
            compact && styles.footerCompact,
          ]}
        >
          <Text style={styles.progressLabel}>
            {APP_INTRODUCTION_COPY.progressLabel(index, APP_INTRODUCTION_TOTAL)}
          </Text>
          <Pressable
            accessibilityRole="button"
            accessibilityLabel={ctaLabel}
            onPress={onContinue}
            style={({ pressed }) => [styles.primary, pressed && styles.pressed]}
          >
            <Text style={styles.primaryText}>{ctaLabel}</Text>
          </Pressable>
        </View>
      </SafeAreaView>
    </View>
  );
}

const styles = StyleSheet.create({
  boot: {
    flex: 1,
    alignItems: 'center',
    justifyContent: 'center',
    backgroundColor: ui.page,
  },
  // Same calm page color as Home (sign-in keeps its own onboarding colors).
  root: {
    flex: 1,
    backgroundColor: ui.page,
  },
  safe: {
    flex: 1,
  },
  topBar: {
    flexDirection: 'row',
    alignItems: 'center',
    justifyContent: 'space-between',
    paddingTop: 6,
    paddingBottom: 4,
    minHeight: 44,
  },
  topAction: {
    minWidth: 64,
    paddingVertical: 8,
  },
  topActionEnd: {
    alignItems: 'flex-end',
  },
  topActionSpacer: {
    minWidth: 64,
  },
  topActionText: {
    fontSize: 15,
    fontFamily: 'Poppins_600SemiBold',
    color: ONBOARDING_TOKENS.muted,
  },
  progressRow: {
    flexDirection: 'row',
    alignItems: 'center',
    gap: 8,
  },
  dot: {
    width: 8,
    height: 8,
    borderRadius: 4,
  },
  dotActive: {
    width: 22,
    backgroundColor: ONBOARDING_TOKENS.charcoal,
  },
  dotIdle: {
    backgroundColor: 'rgba(37,37,37,0.18)',
  },
  page: {
    flex: 1,
    alignItems: 'center',
    justifyContent: 'center',
    paddingBottom: 8,
  },
  illustration: {
    marginBottom: 28,
    alignItems: 'center',
    justifyContent: 'center',
    minHeight: 220,
  },
  illustrationCompact: {
    marginBottom: 16,
    minHeight: 180,
  },
  heading: {
    fontSize: 28,
    lineHeight: 34,
    fontFamily: 'Poppins_700Bold',
    color: ONBOARDING_TOKENS.charcoal,
    letterSpacing: -0.7,
    textAlign: 'center',
    paddingHorizontal: 4,
  },
  headingCompact: {
    fontSize: 24,
    lineHeight: 30,
  },
  description: {
    marginTop: 14,
    fontSize: 15,
    lineHeight: 22,
    fontFamily: 'Poppins_400Regular',
    color: ONBOARDING_TOKENS.muted,
    textAlign: 'center',
    maxWidth: 340,
  },
  descriptionCompact: {
    marginTop: 10,
    fontSize: 14,
    lineHeight: 20,
  },
  footer: {
    gap: 12,
    paddingTop: 8,
    paddingBottom: 10,
  },
  footerCompact: {
    gap: 8,
    paddingBottom: 6,
  },
  progressLabel: {
    textAlign: 'center',
    fontSize: 13,
    fontFamily: 'Poppins_600SemiBold',
    color: ONBOARDING_TOKENS.muted,
    letterSpacing: 0.2,
  },
  primary: {
    minHeight: 54,
    borderRadius: ONBOARDING_TOKENS.buttonRadius,
    alignItems: 'center',
    justifyContent: 'center',
    backgroundColor: ONBOARDING_TOKENS.primaryButton,
    shadowColor: '#252525',
    shadowOpacity: 0.16,
    shadowRadius: 12,
    shadowOffset: { width: 0, height: 7 },
    elevation: 3,
  },
  primaryText: {
    fontSize: 16,
    fontFamily: 'Poppins_700Bold',
    color: ONBOARDING_TOKENS.primaryButtonText,
  },
  pressed: {
    opacity: 0.9,
    transform: [{ scale: 0.985 }],
  },
});
