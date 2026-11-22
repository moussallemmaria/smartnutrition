import { StyleSheet, View } from 'react-native';
import { WELCOME_TOKENS } from '../lib/welcomeUi';

/**
 * Soft monochrome butter-yellow depth — organic blobs only (no other pastels).
 * Inspired by modern glass-app atmospheres; palette stays Design System yellow.
 */
export function ButterYellowAtmosphere() {
  return (
    <View pointerEvents="none" style={StyleSheet.absoluteFill}>
      <View style={[styles.blob, styles.blobTopLeft]} />
      <View style={[styles.blob, styles.blobTopRight]} />
      <View style={[styles.blob, styles.blobMid]} />
      <View style={[styles.blob, styles.blobBottom]} />
    </View>
  );
}

const styles = StyleSheet.create({
  blob: {
    position: 'absolute',
    borderRadius: 999,
  },
  blobTopLeft: {
    top: -90,
    left: -110,
    width: 280,
    height: 280,
    backgroundColor: WELCOME_TOKENS.butterYellow,
    opacity: 0.95,
  },
  blobTopRight: {
    top: 40,
    right: -120,
    width: 260,
    height: 260,
    backgroundColor: WELCOME_TOKENS.butterDeep,
    opacity: 0.55,
  },
  blobMid: {
    top: '38%',
    left: -80,
    width: 220,
    height: 220,
    backgroundColor: WELCOME_TOKENS.butterDeep,
    opacity: 0.35,
  },
  blobBottom: {
    bottom: -100,
    right: -70,
    width: 300,
    height: 300,
    backgroundColor: WELCOME_TOKENS.butterYellow,
    opacity: 0.9,
  },
});
