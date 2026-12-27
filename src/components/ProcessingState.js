import { useEffect } from 'react';
import { AccessibilityInfo, ActivityIndicator, Platform, StyleSheet, Text, View } from 'react-native';
import { font, ui } from '../theme';

// NFR-003. A spinner with words, shown while an AI or planning request runs.
export function ProcessingState({ title, detail = null }) {
  useEffect(() => {
    // Android and web read the live region below; iOS has none, so it is announced here.
    if (Platform.OS === 'ios') AccessibilityInfo.announceForAccessibility(title);
  }, [title]);
  return (
    <View
      accessible
      accessibilityRole="progressbar"
      accessibilityLabel={detail ? `${title} ${detail}` : title}
      accessibilityLiveRegion="polite"
      style={styles.box}
    >
      <View style={styles.row}>
        <ActivityIndicator color={ui.sageInk} />
        <Text style={styles.title}>{title}</Text>
      </View>
      {detail ? <Text style={styles.detail}>{detail}</Text> : null}
    </View>
  );
}

const styles = StyleSheet.create({
  box: { gap: 4, paddingVertical: 10, alignItems: 'center' },
  row: { flexDirection: 'row', alignItems: 'center', justifyContent: 'center', gap: 10 },
  title: { flexShrink: 1, fontFamily: font.semibold, fontSize: 15, color: ui.ink },
  detail: { fontFamily: font.regular, fontSize: 13, color: ui.muted, textAlign: 'center' },
});
