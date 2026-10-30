import { router } from 'expo-router';
import { useEffect } from 'react';
import { ScrollView, StyleSheet, Text, View } from 'react-native';
import { SafeAreaView } from 'react-native-safe-area-context';
import { Brand, GhostButton, PastelBackdrop, PrimaryButton } from '../components/ui';
import { loadSession } from '../session';
import { colors, radius } from '../theme';

export default function Welcome() {
  useEffect(() => {
    loadSession().then((session) => {
      if (session) router.replace('/profile');
    });
  }, []);

  return (
    <View style={styles.root}>
      <PastelBackdrop />
      <SafeAreaView style={styles.safe} edges={['top', 'bottom']}>
        <ScrollView contentContainerStyle={styles.content}>
          <View style={styles.inner}>
            <View style={styles.topbar}>
              <Brand />
              <View style={styles.agePill}>
                <Text style={styles.agePillText}>For ages 18+</Text>
              </View>
            </View>

            <View style={styles.hero}>
              <Text style={styles.eyebrow}>Nutrition, made a little brighter</Text>
              <Text style={styles.display} accessibilityRole="header">
                Your Nutrition,{'\n'}Your Journey.
              </Text>
              <Text style={styles.lead}>
                Feel good about the little choices you make every day.
              </Text>
            </View>

            <View style={styles.actions}>
              <PrimaryButton title="Create account" onPress={() => router.push('/sign-up')} />
              <GhostButton title="Sign in" onPress={() => router.push('/sign-in')} />
            </View>
          </View>
        </ScrollView>
      </SafeAreaView>
    </View>
  );
}

const styles = StyleSheet.create({
  root: {
    flex: 1,
    backgroundColor: colors.background,
  },
  safe: {
    flex: 1,
  },
  content: {
    flexGrow: 1,
    paddingHorizontal: 20,
    paddingTop: 8,
    paddingBottom: 20,
  },
  inner: {
    flex: 1,
    width: '100%',
    maxWidth: 480,
    alignSelf: 'center',
  },
  topbar: {
    flexDirection: 'row',
    alignItems: 'center',
    justifyContent: 'space-between',
    marginBottom: 40,
  },
  agePill: {
    backgroundColor: colors.yellow,
    borderRadius: radius.pill,
    paddingHorizontal: 12,
    paddingVertical: 6,
  },
  agePillText: {
    fontSize: 12,
    fontWeight: '600',
    color: colors.text,
  },
  hero: {
    flex: 1,
    justifyContent: 'center',
    paddingBottom: 24,
  },
  eyebrow: {
    fontSize: 12,
    fontWeight: '700',
    color: colors.muted,
    textTransform: 'uppercase',
    letterSpacing: 1,
  },
  display: {
    fontSize: 40,
    lineHeight: 46,
    fontWeight: '800',
    color: colors.text,
    letterSpacing: -1.2,
    marginTop: 12,
  },
  lead: {
    fontSize: 17,
    lineHeight: 26,
    color: colors.muted,
    marginTop: 16,
    maxWidth: 320,
  },
  actions: {
    gap: 12,
    paddingTop: 12,
  },
});
