import { router } from 'expo-router';
import { ScrollView, StyleSheet, Text, View } from 'react-native';
import { SafeAreaView } from 'react-native-safe-area-context';
import { Brand, GhostButton, PastelBackdrop, PrimaryButton } from '../components/ui';
import { colors, radius } from '../theme';

const SMALL_TILES = [
  { emoji: '📸', label: 'Food insights', color: colors.green },
  { emoji: '💧', label: 'Daily tracking', color: colors.blue },
];

const ROW_TILES = [
  { emoji: '👩‍⚕️', label: 'Dietitians', color: colors.pink },
  { emoji: '🍽️', label: 'Recipes', color: colors.lavender },
  { emoji: '🏪', label: 'Restaurants', color: colors.peach },
];

const CHIPS = [
  { icon: '▦', label: 'Plan', color: colors.green },
  { icon: '⌗', label: 'Understand', color: colors.blue },
  { icon: '♡', label: 'Explore', color: colors.pink },
];

function Tile({ emoji, label, color, style }) {
  return (
    <View style={[styles.tile, { backgroundColor: color }, style]}>
      <Text style={styles.tileEmoji}>{emoji}</Text>
      <Text style={styles.tileLabel}>{label}</Text>
    </View>
  );
}

export default function Welcome() {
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

            <View style={styles.collage} accessibilityElementsHidden importantForAccessibility="no-hide-descendants">
              <View style={styles.collageRow}>
                <View style={[styles.tile, styles.heroTile]}>
                  <Text style={styles.heroEmoji}>🥗</Text>
                  <Text style={styles.heroLabel}>Your plan</Text>
                  <Text style={styles.heroSub}>Made for you</Text>
                </View>
                <View style={styles.collageColumn}>
                  {SMALL_TILES.map((tile) => (
                    <Tile key={tile.label} {...tile} style={styles.flexTile} />
                  ))}
                </View>
              </View>
              <View style={styles.collageRow}>
                {ROW_TILES.map((tile) => (
                  <Tile key={tile.label} {...tile} style={styles.flexTile} />
                ))}
              </View>
            </View>

            <Text style={styles.eyebrow}>Nutrition, made a little brighter</Text>
            <Text style={styles.display} accessibilityRole="header">
              Your Nutrition, Your Journey.
            </Text>
            <Text style={styles.lead}>Feel good about the little choices you make every day.</Text>

            <View style={styles.chips} accessibilityElementsHidden importantForAccessibility="no-hide-descendants">
              {CHIPS.map((chip) => (
                <View key={chip.label} style={[styles.chip, { backgroundColor: chip.color }]}>
                  <Text style={styles.chipText}>
                    {chip.icon} {chip.label}
                  </Text>
                </View>
              ))}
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
    marginBottom: 20,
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
  collage: {
    gap: 10,
    marginBottom: 24,
  },
  collageRow: {
    flexDirection: 'row',
    gap: 10,
  },
  collageColumn: {
    flex: 1,
    gap: 10,
  },
  tile: {
    borderRadius: radius.tile,
    padding: 14,
    justifyContent: 'flex-end',
  },
  flexTile: {
    flex: 1,
    minHeight: 92,
  },
  heroTile: {
    flex: 1.25,
    minHeight: 194,
    backgroundColor: colors.yellow,
  },
  heroEmoji: {
    fontSize: 44,
    marginBottom: 'auto',
  },
  heroLabel: {
    fontSize: 18,
    fontWeight: '800',
    color: colors.text,
  },
  heroSub: {
    fontSize: 13,
    color: colors.muted,
    marginTop: 2,
  },
  tileEmoji: {
    fontSize: 26,
    marginBottom: 'auto',
  },
  tileLabel: {
    fontSize: 13,
    fontWeight: '700',
    color: colors.text,
    marginTop: 8,
  },
  eyebrow: {
    fontSize: 12,
    fontWeight: '700',
    color: colors.muted,
    textTransform: 'uppercase',
    letterSpacing: 1,
  },
  display: {
    fontSize: 36,
    lineHeight: 40,
    fontWeight: '800',
    color: colors.text,
    letterSpacing: -1,
    marginTop: 8,
  },
  lead: {
    fontSize: 15,
    lineHeight: 22,
    color: colors.muted,
    marginTop: 10,
  },
  chips: {
    flexDirection: 'row',
    flexWrap: 'wrap',
    gap: 8,
    marginTop: 18,
  },
  chip: {
    borderRadius: radius.pill,
    paddingHorizontal: 12,
    paddingVertical: 7,
  },
  chipText: {
    fontSize: 12,
    fontWeight: '600',
    color: colors.text,
  },
  actions: {
    gap: 12,
    marginTop: 'auto',
    paddingTop: 28,
  },
});
