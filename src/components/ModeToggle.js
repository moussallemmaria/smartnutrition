import { Pressable, StyleSheet, Text } from 'react-native';
import { colors, radius } from '../theme';

/** FR-076: an on/off choice such as a visit mode (Online, In person). */
export function ModeToggle({ label, value, onChange, disabled }) {
  return (
    <Pressable
      accessibilityRole="checkbox"
      accessibilityState={{ checked: value, disabled }}
      accessibilityLabel={label}
      disabled={disabled}
      onPress={() => onChange(!value)}
      style={[styles.toggle, value ? styles.toggleOn : null]}
    >
      <Text style={[styles.toggleText, value ? styles.toggleTextOn : null]}>{value ? '✓ ' : ''}{label}</Text>
    </Pressable>
  );
}

const styles = StyleSheet.create({
  toggle: { borderWidth: 1, borderColor: colors.border, borderRadius: radius.card, paddingHorizontal: 12, paddingVertical: 8, backgroundColor: colors.white },
  toggleOn: { borderColor: colors.focus, backgroundColor: colors.green },
  toggleText: { fontSize: 14, color: colors.text },
  toggleTextOn: { fontWeight: '600' },
});
