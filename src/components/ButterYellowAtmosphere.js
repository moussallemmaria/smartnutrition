import { StyleSheet, View } from 'react-native';
import { ui } from '../theme';

/**
 * Soft backdrop for authentication screens: the same calm page color and tones as
 * Home, Intro and Get Started (2026-12-08), with gentle accent washes.
 * Export name kept for compatibility with older AuthLayout imports/tests.
 */
export function ButterYellowAtmosphere() {
  return (
    <View pointerEvents="none" style={StyleSheet.absoluteFill}>
      <View style={styles.base} />
      <View style={styles.wash} />
      <View style={styles.glow} />
      <View style={styles.glowSoft} />
      <View style={styles.peachHint} />
    </View>
  );
}

const styles = StyleSheet.create({
  base: {
    ...StyleSheet.absoluteFillObject,
    backgroundColor: ui.page,
  },
  wash: {
    ...StyleSheet.absoluteFillObject,
    backgroundColor: ui.page,
    opacity: 1,
  },
  glow: {
    position: 'absolute',
    top: '18%',
    left: '8%',
    right: '8%',
    height: '42%',
    borderRadius: 999,
    backgroundColor: ui.sand,
    opacity: 0.45,
  },
  glowSoft: {
    position: 'absolute',
    top: '28%',
    left: '18%',
    right: '18%',
    height: '28%',
    borderRadius: 999,
    backgroundColor: ui.card,
    opacity: 0.45,
  },
  peachHint: {
    position: 'absolute',
    bottom: '8%',
    right: '12%',
    width: 120,
    height: 120,
    borderRadius: 999,
    backgroundColor: ui.sage,
    opacity: 0.35,
  },
});
