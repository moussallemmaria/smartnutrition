import { StyleSheet, View } from 'react-native';
import { ui } from '../theme';

/**
 * Calm Get Started backdrop: the same page color and soft tones as Home and the
 * startup splash (2026-12-08). Soft wash — no large corner circles.
 */
export function WelcomeAtmosphere() {
  return (
    <View pointerEvents="none" style={StyleSheet.absoluteFill}>
      <View style={styles.base} />
      <View style={styles.wash} />
      <View style={styles.glow} />
      <View style={styles.glowSoft} />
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
    top: '26%',
    left: '10%',
    right: '10%',
    height: '44%',
    borderRadius: 999,
    backgroundColor: ui.sand,
    opacity: 0.55,
  },
  glowSoft: {
    position: 'absolute',
    top: '34%',
    left: '22%',
    right: '22%',
    height: '30%',
    borderRadius: 999,
    backgroundColor: ui.card,
    opacity: 0.5,
  },
});
