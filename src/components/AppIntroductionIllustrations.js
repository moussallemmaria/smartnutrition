import { StyleSheet, Text, View } from 'react-native';
import { ONBOARDING_TOKENS } from '../lib/onboardingTheme';

/**
 * Five distinct introduction illustrations — shared pastel style, different subjects.
 * View composition (no react-native-svg / no mascot character / no emoji).
 */

const C = Object.freeze({
  cream: ONBOARDING_TOKENS.cream || '#FFFEFC',
  butter: ONBOARDING_TOKENS.butterYellow || '#FFF4C7',
  butterDeep: ONBOARDING_TOKENS.butterDeep || '#FFE59A',
  peach: ONBOARDING_TOKENS.peach || '#FFECE1',
  green: ONBOARDING_TOKENS.green || '#E5F3DC',
  greenDeep: '#9DC484',
  broccoli: '#B5D39A',
  blue: ONBOARDING_TOKENS.blue || '#E3F1FF',
  blueDeep: '#8EC8E8',
  lavender: ONBOARDING_TOKENS.lavender || '#EEE7FA',
  pink: '#FCE5EE',
  tomato: '#F5C4C0',
  tomatoDeep: '#E8A8A4',
  protein: '#FFD4C2',
  charcoal: ONBOARDING_TOKENS.charcoal || '#252525',
  muted: ONBOARDING_TOKENS.muted || '#696969',
  white: '#FFFEFC',
  stem: '#C5DFB0',
  pit: '#C4A484',
  board: '#F5E6D3',
  ink: 'rgba(37,37,37,0.78)',
});

function Stage({ size, children, tint = C.butter }) {
  return (
    <View style={[styles.stage, { width: size, height: size }]} accessibilityElementsHidden>
      <View
        style={[
          styles.glow,
          {
            width: size * 0.86,
            height: size * 0.86,
            borderRadius: size * 0.43,
            backgroundColor: tint,
          },
        ]}
      />
      <View style={[styles.canvas, { width: size * 0.92, height: size * 0.92 }]}>{children}</View>
    </View>
  );
}

function SoftShadow(extra) {
  return {
    shadowColor: '#252525',
    shadowOpacity: 0.1,
    shadowRadius: 10,
    shadowOffset: { width: 0, height: 5 },
    elevation: 2,
    ...extra,
  };
}

/** Card 1 — colorful fresh produce arrangement (no character). */
export function FreshProduceIllustration({ size = 220 }) {
  return (
    <Stage size={size} tint={C.green}>
      <View style={[styles.board, SoftShadow(), { width: size * 0.72, height: size * 0.48, borderRadius: 28 }]}>
        <View style={[styles.produceApple, { left: '8%', top: '18%' }]} />
        <View style={[styles.produceLeaf, { left: '22%', top: '10%' }]} />
        <View style={[styles.produceOrange, { left: '34%', top: '22%' }]} />
        <View style={[styles.produceBroccoli, { right: '16%', top: '14%' }]}>
          <View style={styles.broccoliFloret} />
          <View style={[styles.broccoliFloret, { left: 10, top: -4 }]} />
          <View style={[styles.broccoliStem, { left: 8 }]} />
        </View>
        <View style={[styles.produceCarrot, { left: '18%', bottom: '16%' }]} />
        <View style={[styles.produceBerry, { left: '48%', bottom: '22%' }]} />
        <View style={[styles.produceBerry, { left: '58%', bottom: '18%', backgroundColor: C.lavender }]} />
        <View style={[styles.produceAvocado, { right: '10%', bottom: '14%' }]}>
          <View style={styles.avocadoPit} />
        </View>
        <View style={[styles.produceLemon, { right: '28%', top: '42%' }]} />
      </View>
    </Stage>
  );
}

/** Card 2 — personalized meal bowl / plate. */
export function PersonalizedMealIllustration({ size = 220 }) {
  const bowl = size * 0.58;
  return (
    <Stage size={size} tint={C.peach}>
      <View style={[styles.personChip, SoftShadow(), { top: size * 0.08, right: size * 0.1 }]}>
        <View style={styles.personAvatar} />
        <View style={styles.personLines}>
          <View style={[styles.personLine, { width: 28 }]} />
          <View style={[styles.personLine, { width: 18 }]} />
        </View>
      </View>
      <View
        style={[
          styles.bowlOuter,
          SoftShadow(),
          {
            width: bowl,
            height: bowl * 0.72,
            borderRadius: bowl * 0.36,
            marginTop: size * 0.16,
          },
        ]}
      >
        <View style={[styles.bowlInner, { width: bowl * 0.86, height: bowl * 0.52, borderRadius: bowl * 0.28 }]}>
          <View style={[styles.mealGreens, { width: '88%', height: '42%' }]} />
          <View style={[styles.mealGrain, { left: '12%', top: '38%' }]} />
          <View style={[styles.mealProtein, { right: '14%', top: '34%' }]} />
          <View style={[styles.mealTomato, { left: '42%', top: '28%' }]} />
          <View style={[styles.mealCuke, { left: '28%', bottom: '12%' }]} />
          <View style={[styles.mealCuke, { left: '40%', bottom: '10%' }]} />
        </View>
      </View>
      <View style={[styles.prefPill, { bottom: size * 0.1, left: size * 0.12 }]}>
        <Text style={styles.prefPillText}>For you</Text>
      </View>
      <View style={[styles.prefPill, { bottom: size * 0.1, right: size * 0.12, backgroundColor: C.lavender }]}>
        <Text style={styles.prefPillText}>Balanced</Text>
      </View>
    </Stage>
  );
}

/** Card 3 — food analysis: plate + magnifier + nutrition readout. */
export function FoodAnalysisIllustration({ size = 220 }) {
  return (
    <Stage size={size} tint={C.blue}>
      <View
        style={[
          styles.analysisPlate,
          SoftShadow(),
          { width: size * 0.48, height: size * 0.48, borderRadius: size * 0.24, left: size * 0.08, top: size * 0.22 },
        ]}
      >
        <View style={[styles.mealGreens, { width: '70%', height: 18, top: '28%' }]} />
        <View style={[styles.mealProtein, { left: '22%', top: '48%', width: 36, height: 22 }]} />
        <View style={[styles.mealTomato, { right: '22%', top: '52%' }]} />
      </View>
      <View style={[styles.lensRing, SoftShadow(), { width: size * 0.34, height: size * 0.34, right: size * 0.1, top: size * 0.14 }]}>
        <View style={styles.lensGlass} />
        <View style={styles.lensHandle} />
      </View>
      <View style={[styles.nutriCard, SoftShadow(), { right: size * 0.06, bottom: size * 0.12, width: size * 0.42 }]}>
        <View style={[styles.nutriBar, { width: '78%', backgroundColor: C.greenDeep }]} />
        <View style={[styles.nutriBar, { width: '55%', backgroundColor: C.blueDeep }]} />
        <View style={[styles.nutriBar, { width: '40%', backgroundColor: C.tomatoDeep }]} />
        <Text style={styles.nutriLabel}>kcal · macros</Text>
      </View>
    </Stage>
  );
}

/** Card 4 — water, steps, progress chart. */
export function ProgressTrackingIllustration({ size = 220 }) {
  return (
    <Stage size={size} tint={C.lavender}>
      <View style={[styles.bottle, SoftShadow(), { left: size * 0.1, top: size * 0.18 }]}>
        <View style={styles.bottleCap} />
        <View style={styles.bottleBody}>
          <View style={styles.bottleWater} />
        </View>
      </View>
      <View style={[styles.chartCard, SoftShadow(), { right: size * 0.08, top: size * 0.16, width: size * 0.48 }]}>
        <View style={styles.chartRow}>
          {[0.35, 0.55, 0.42, 0.78, 0.62, 0.9, 0.7].map((h, i) => (
            <View
              key={i}
              style={[
                styles.chartBar,
                {
                  height: 54 * h,
                  backgroundColor: i === 5 ? C.greenDeep : C.blueDeep,
                },
              ]}
            />
          ))}
        </View>
        <View style={styles.chartTrend} />
      </View>
      <View style={[styles.stepsPill, SoftShadow(), { bottom: size * 0.12, alignSelf: 'center' }]}>
        <View style={styles.stepsDot} />
        <View>
          <View style={[styles.personLine, { width: 52, marginBottom: 4 }]} />
          <View style={[styles.personLine, { width: 36, backgroundColor: C.greenDeep }]} />
        </View>
      </View>
    </Stage>
  );
}

/** Card 5 — profile checklist / preferences personalization. */
export function PersonalizationIllustration({ size = 220 }) {
  return (
    <Stage size={size} tint={C.pink}>
      <View style={[styles.profileCard, SoftShadow(), { width: size * 0.72, marginTop: size * 0.08 }]}>
        <View style={styles.profileHeader}>
          <View style={styles.profileAvatarLarge} />
          <View style={{ gap: 6 }}>
            <View style={[styles.personLine, { width: 72 }]} />
            <View style={[styles.personLine, { width: 48 }]} />
          </View>
        </View>
        {[
          { done: true, tint: C.green },
          { done: true, tint: C.blue },
          { done: false, tint: C.butterDeep },
          { done: false, tint: C.lavender },
        ].map((row, i) => (
          <View key={i} style={styles.checkRow}>
            <View style={[styles.checkBox, { backgroundColor: row.done ? row.tint : C.cream, borderColor: row.tint }]}>
              {row.done ? <View style={styles.checkMark} /> : null}
            </View>
            <View style={[styles.personLine, { width: 70 + (i % 2) * 18, flex: 1 }]} />
          </View>
        ))}
      </View>
      <View style={[styles.prefChipRow, { bottom: size * 0.06 }]}>
        <View style={[styles.prefChip, { backgroundColor: C.green }]} />
        <View style={[styles.prefChip, { backgroundColor: C.peach }]} />
        <View style={[styles.prefChip, { backgroundColor: C.lavender }]} />
      </View>
    </Stage>
  );
}

const ILLUSTRATION_BY_ID = Object.freeze({
  introduction: FreshProduceIllustration,
  'meal-planning': PersonalizedMealIllustration,
  'food-intelligence': FoodAnalysisIllustration,
  'progress-tracking': ProgressTrackingIllustration,
  personalization: PersonalizationIllustration,
});

export function AppIntroductionIllustration({ screenId, size = 220 }) {
  const Comp = ILLUSTRATION_BY_ID[screenId] || FreshProduceIllustration;
  return <Comp size={size} />;
}

export const APP_INTRODUCTION_ILLUSTRATION_IDS = Object.freeze(Object.keys(ILLUSTRATION_BY_ID));

const styles = StyleSheet.create({
  stage: {
    alignItems: 'center',
    justifyContent: 'center',
  },
  glow: {
    position: 'absolute',
    opacity: 0.85,
  },
  canvas: {
    alignItems: 'center',
    justifyContent: 'center',
  },
  board: {
    backgroundColor: C.board,
    borderWidth: 1.5,
    borderColor: 'rgba(255,255,255,0.9)',
    overflow: 'hidden',
  },
  produceApple: {
    position: 'absolute',
    width: 34,
    height: 34,
    borderRadius: 17,
    backgroundColor: C.tomato,
  },
  produceLeaf: {
    position: 'absolute',
    width: 14,
    height: 18,
    borderRadius: 8,
    backgroundColor: C.greenDeep,
    transform: [{ rotate: '28deg' }],
  },
  produceOrange: {
    position: 'absolute',
    width: 30,
    height: 30,
    borderRadius: 15,
    backgroundColor: C.butterDeep,
  },
  produceBroccoli: {
    position: 'absolute',
    width: 36,
    height: 40,
  },
  broccoliFloret: {
    position: 'absolute',
    width: 18,
    height: 18,
    borderRadius: 9,
    backgroundColor: C.broccoli,
  },
  broccoliStem: {
    position: 'absolute',
    top: 16,
    width: 10,
    height: 16,
    borderRadius: 4,
    backgroundColor: C.stem,
  },
  produceCarrot: {
    position: 'absolute',
    width: 14,
    height: 36,
    borderRadius: 7,
    backgroundColor: '#F5B888',
    transform: [{ rotate: '-28deg' }],
  },
  produceBerry: {
    position: 'absolute',
    width: 14,
    height: 14,
    borderRadius: 7,
    backgroundColor: C.pink,
  },
  produceAvocado: {
    position: 'absolute',
    width: 32,
    height: 40,
    borderRadius: 16,
    backgroundColor: C.broccoli,
    alignItems: 'center',
    justifyContent: 'center',
  },
  avocadoPit: {
    width: 12,
    height: 12,
    borderRadius: 6,
    backgroundColor: C.pit,
  },
  produceLemon: {
    position: 'absolute',
    width: 22,
    height: 22,
    borderRadius: 11,
    backgroundColor: C.butter,
    borderWidth: 2,
    borderColor: C.butterDeep,
  },
  personChip: {
    position: 'absolute',
    flexDirection: 'row',
    alignItems: 'center',
    gap: 8,
    backgroundColor: C.cream,
    paddingHorizontal: 10,
    paddingVertical: 8,
    borderRadius: 18,
    borderWidth: 1,
    borderColor: 'rgba(255,255,255,0.95)',
    zIndex: 2,
  },
  personAvatar: {
    width: 22,
    height: 22,
    borderRadius: 11,
    backgroundColor: C.blueDeep,
  },
  personLines: {
    gap: 4,
  },
  personLine: {
    height: 5,
    borderRadius: 3,
    backgroundColor: 'rgba(37,37,37,0.16)',
  },
  bowlOuter: {
    backgroundColor: C.cream,
    alignItems: 'center',
    justifyContent: 'center',
    borderWidth: 2,
    borderColor: '#F5D4C4',
  },
  bowlInner: {
    backgroundColor: C.peach,
    overflow: 'hidden',
    alignItems: 'center',
  },
  mealGreens: {
    position: 'absolute',
    backgroundColor: C.broccoli,
    borderRadius: 10,
    top: '18%',
  },
  mealGrain: {
    position: 'absolute',
    width: 42,
    height: 28,
    borderRadius: 12,
    backgroundColor: C.butterDeep,
  },
  mealProtein: {
    position: 'absolute',
    width: 40,
    height: 26,
    borderRadius: 10,
    backgroundColor: C.protein,
  },
  mealTomato: {
    position: 'absolute',
    width: 16,
    height: 16,
    borderRadius: 8,
    backgroundColor: C.tomato,
  },
  mealCuke: {
    position: 'absolute',
    width: 16,
    height: 10,
    borderRadius: 5,
    backgroundColor: C.green,
    borderWidth: 1,
    borderColor: C.greenDeep,
  },
  prefPill: {
    position: 'absolute',
    backgroundColor: C.green,
    paddingHorizontal: 12,
    paddingVertical: 6,
    borderRadius: 14,
  },
  prefPillText: {
    fontSize: 11,
    fontWeight: '700',
    color: C.charcoal,
  },
  analysisPlate: {
    position: 'absolute',
    backgroundColor: C.cream,
    borderWidth: 2,
    borderColor: 'rgba(255,255,255,0.95)',
    overflow: 'hidden',
    alignItems: 'center',
  },
  lensRing: {
    position: 'absolute',
    borderRadius: 999,
    borderWidth: 8,
    borderColor: C.charcoal,
    backgroundColor: 'rgba(227,241,255,0.55)',
    alignItems: 'center',
    justifyContent: 'center',
  },
  lensGlass: {
    width: '62%',
    height: '62%',
    borderRadius: 999,
    backgroundColor: 'rgba(255,254,252,0.35)',
  },
  lensHandle: {
    position: 'absolute',
    width: 12,
    height: 36,
    borderRadius: 6,
    backgroundColor: C.charcoal,
    bottom: -28,
    right: 8,
    transform: [{ rotate: '38deg' }],
  },
  nutriCard: {
    position: 'absolute',
    backgroundColor: C.cream,
    borderRadius: 16,
    paddingHorizontal: 12,
    paddingVertical: 12,
    gap: 7,
    borderWidth: 1,
    borderColor: 'rgba(255,255,255,0.95)',
  },
  nutriBar: {
    height: 8,
    borderRadius: 4,
  },
  nutriLabel: {
    marginTop: 2,
    fontSize: 10,
    fontWeight: '600',
    color: C.muted,
  },
  bottle: {
    position: 'absolute',
    alignItems: 'center',
    width: 44,
  },
  bottleCap: {
    width: 18,
    height: 10,
    borderRadius: 4,
    backgroundColor: C.blueDeep,
    marginBottom: 2,
  },
  bottleBody: {
    width: 36,
    height: 88,
    borderRadius: 12,
    backgroundColor: 'rgba(227,241,255,0.95)',
    borderWidth: 2,
    borderColor: C.blueDeep,
    overflow: 'hidden',
    justifyContent: 'flex-end',
  },
  bottleWater: {
    height: '58%',
    width: '100%',
    backgroundColor: C.blueDeep,
  },
  chartCard: {
    position: 'absolute',
    backgroundColor: C.cream,
    borderRadius: 18,
    paddingHorizontal: 12,
    paddingTop: 14,
    paddingBottom: 12,
    borderWidth: 1,
    borderColor: 'rgba(255,255,255,0.95)',
  },
  chartRow: {
    flexDirection: 'row',
    alignItems: 'flex-end',
    gap: 5,
    height: 56,
  },
  chartBar: {
    width: 10,
    borderRadius: 5,
  },
  chartTrend: {
    marginTop: 10,
    height: 3,
    borderRadius: 2,
    backgroundColor: C.greenDeep,
    width: '70%',
  },
  stepsPill: {
    position: 'absolute',
    flexDirection: 'row',
    alignItems: 'center',
    gap: 10,
    backgroundColor: C.cream,
    paddingHorizontal: 14,
    paddingVertical: 10,
    borderRadius: 18,
    borderWidth: 1,
    borderColor: 'rgba(255,255,255,0.95)',
  },
  stepsDot: {
    width: 22,
    height: 22,
    borderRadius: 11,
    backgroundColor: C.greenDeep,
  },
  profileCard: {
    backgroundColor: C.cream,
    borderRadius: 22,
    paddingHorizontal: 16,
    paddingVertical: 16,
    gap: 10,
    borderWidth: 1,
    borderColor: 'rgba(255,255,255,0.95)',
  },
  profileHeader: {
    flexDirection: 'row',
    alignItems: 'center',
    gap: 12,
    marginBottom: 4,
  },
  profileAvatarLarge: {
    width: 36,
    height: 36,
    borderRadius: 18,
    backgroundColor: C.lavender,
    borderWidth: 2,
    borderColor: C.blueDeep,
  },
  checkRow: {
    flexDirection: 'row',
    alignItems: 'center',
    gap: 10,
  },
  checkBox: {
    width: 18,
    height: 18,
    borderRadius: 6,
    borderWidth: 2,
    alignItems: 'center',
    justifyContent: 'center',
  },
  checkMark: {
    width: 8,
    height: 5,
    borderLeftWidth: 2,
    borderBottomWidth: 2,
    borderColor: C.charcoal,
    transform: [{ rotate: '-45deg' }, { translateY: -1 }],
  },
  prefChipRow: {
    position: 'absolute',
    flexDirection: 'row',
    gap: 8,
  },
  prefChip: {
    width: 36,
    height: 14,
    borderRadius: 8,
  },
});
