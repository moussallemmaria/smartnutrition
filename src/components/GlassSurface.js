import { StyleSheet, View } from 'react-native';
import { AUTH_COLORS, AUTH_RADIUS } from '../lib/authUi';

/**
 * Soft frosted panel for authentication forms.
 * Colors follow the active onboarding / auth theme tokens.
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
    borderRadius: AUTH_RADIUS.glass,
    backgroundColor: AUTH_COLORS.glassFill,
    borderWidth: 1.5,
    borderColor: AUTH_COLORS.glassBorder,
    overflow: 'hidden',
    shadowColor: AUTH_COLORS.shadow,
    shadowOpacity: 0.26,
    shadowRadius: 22,
    shadowOffset: { width: 0, height: 12 },
    elevation: 5,
  },
  shellCompact: {
    borderRadius: 24,
  },
  rim: {
    ...StyleSheet.absoluteFillObject,
    borderRadius: AUTH_RADIUS.glass,
    borderWidth: 1,
    borderColor: 'rgba(255,255,255,0.62)',
  },
  sheen: {
    position: 'absolute',
    top: 0,
    left: 0,
    right: 0,
    height: '38%',
    backgroundColor: 'rgba(255,255,255,0.28)',
  },
  content: {
    paddingHorizontal: 24,
    paddingTop: 26,
    paddingBottom: 22,
  },
  contentCompact: {
    paddingHorizontal: 20,
    paddingTop: 20,
    paddingBottom: 16,
  },
});
