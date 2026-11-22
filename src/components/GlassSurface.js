import { StyleSheet, View } from 'react-native';
import { WELCOME_TOKENS } from '../lib/welcomeUi';

/**
 * Multi-layer frosted glass panel (specular edge + soft fill).
 * No expo-blur — depth comes from stacked translucent layers.
 */
export function GlassSurface({ children, style, compact = false }) {
  return (
    <View style={[styles.shell, compact && styles.shellCompact, style]}>
      <View pointerEvents="none" style={styles.rim} />
      <View pointerEvents="none" style={styles.sheen} />
      <View style={[styles.content, compact && styles.contentCompact]}>{children}</View>
    </View>
  );
}

const styles = StyleSheet.create({
  shell: {
    width: '100%',
    borderRadius: WELCOME_TOKENS.glassRadius,
    backgroundColor: WELCOME_TOKENS.glassFill,
    borderWidth: 1.5,
    borderColor: WELCOME_TOKENS.glassBorder,
    overflow: 'hidden',
    shadowColor: '#C9B57A',
    shadowOpacity: 0.24,
    shadowRadius: 30,
    shadowOffset: { width: 0, height: 16 },
    elevation: 6,
  },
  shellCompact: {
    borderRadius: 32,
  },
  rim: {
    ...StyleSheet.absoluteFillObject,
    borderRadius: WELCOME_TOKENS.glassRadius,
    borderWidth: 1,
    borderColor: 'rgba(255,255,255,0.55)',
  },
  sheen: {
    position: 'absolute',
    top: 0,
    left: 0,
    right: 0,
    height: '42%',
    backgroundColor: 'rgba(255,255,255,0.28)',
  },
  content: {
    paddingHorizontal: 26,
    paddingTop: 28,
    paddingBottom: 24,
  },
  contentCompact: {
    paddingHorizontal: 20,
    paddingTop: 22,
    paddingBottom: 18,
  },
});
